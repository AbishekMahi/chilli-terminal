// The list of sessions: drawing it, order, groups, renaming, dragging, and the menus of a session and a group. Order, group names and
// closed groups are kept in this browser's storage by session id.
(function () {
  "use strict";
  const mk = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt != null) e.textContent = txt;
    return e;
  };
  const PAL = ["#e8743b", "#4aa3df", "#7bc86c", "#c678dd", "#e5c07b", "#56b6c2", "#e06c75", "#98a6c4"];
  let renaming = null,
    groups = store.get("groups", {}),
    collapsed = store.get("gcol", {}),
    saved = store.get("tord", []),
    editing = null,
    seenN = -1,
    gorder = store.get("gord", []);
  if (!groups || typeof groups !== "object" || Array.isArray(groups)) groups = {};
  if (!collapsed || typeof collapsed !== "object") collapsed = {};
  if (!Array.isArray(saved)) saved = [];
  if (!Array.isArray(gorder)) gorder = [];
  // no prototype, so a group can be named "__proto__" or "constructor"
  groups = Object.assign(Object.create(null), groups);
  collapsed = Object.assign(Object.create(null), collapsed);
  const colour = n => PAL[Math.max(0, gorder.indexOf(n)) % PAL.length];
  // A redraw while a name is typed or a session is dragged waits until that ends (listedit.js says why).
  const LE = window.ListEdit;
  let listDrag = false,
    pressed = false,
    pendingDraw = false;
  const flushDraw = () => {
    if (pendingDraw) drawCards();
  };
  const inList = e => e.target && e.target.closest && e.target.closest("#cards");
  document.addEventListener(
    "mousedown",
    e => {
      if (e.button === 0 && inList(e)) pressed = true;
    },
    true,
  );
  // the click for this press comes in the same task, so draw after it
  document.addEventListener(
    "mouseup",
    () => {
      if (pressed) {
        pressed = false;
        setTimeout(flushDraw, 0);
      }
    },
    true,
  );
  document.addEventListener(
    "dragstart",
    e => {
      pressed = false;
      if (inList(e)) listDrag = true;
    },
    true,
  );
  document.addEventListener(
    "drop",
    () => {
      listDrag = false; // the drop itself draws the list
    },
    true,
  );
  document.addEventListener(
    "dragend",
    () => {
      listDrag = false;
      pressed = false;
      flushDraw();
    },
    true,
  );
  // no mouse move comes during a drag, so a move without a button means that any press or drag is over
  document.addEventListener(
    "mousemove",
    e => {
      if ((listDrag || pressed) && !e.buttons) {
        listDrag = false;
        pressed = false;
        flushDraw();
      }
    },
    true,
  );
  addEventListener("blur", () => {
    if (pressed) {
      pressed = false;
      setTimeout(flushDraw, 0);
    }
  }); // released outside the window
  const persist = () => {
    const live = new Set(tabs.map(t => String(t.id)));
    for (const k of Object.keys(groups)) if (!live.has(k)) delete groups[k];
    store.set("groups", groups);
    store.set("gcol", collapsed);
    saved = tabs.map(t => t.id);
    store.set("tord", saved);
    gorder = gorder.filter(g => Object.values(groups).includes(g));
    store.set("gord", gorder);
  };
  // our own question: window.confirm would stop the whole window
  // a session on a machine is always asked about; "don't ask again" is for this computer
  function askClose(list, go) {
    if (list.some(t => t.machine && !t.ended)) return Machines.askClose(list, go);
    const live = list.filter(t => !t.ended);
    if (!live.length || store.get("noConfirmClose", false)) {
      go();
      return;
    }
    const many = live.length > 1;
    const names =
      live.slice(0, 4).map(tabTitle).join(", ") + (live.length > 4 ? " and " + (live.length - 4) + " more" : "");
    const text =
      names +
      " will end and any program running in " +
      (many ? "them" : "it") +
      " is stopped. This can't be undone." +
      (window.queueLeft ? queueLeft(live) : "");
    const title = many ? "Close " + live.length + " sessions?" : "Close this session?";
    askOnce(title, [mk("p", "", text)], "Close", "noConfirmClose", go);
  }
  window.askClose = askClose;
  const gOf = t => groups[t.id] || "";
  function applyOrder() {
    if (seenN === tabs.length) return;
    seenN = tabs.length;
    const ix = id => {
      const i = saved.indexOf(id);
      return i < 0 ? 1e9 : i;
    };
    const idx = new Map(tabs.map((t, i) => [t, i]));
    tabs.sort((a, b) => ix(a.id) - ix(b.id) || idx.get(a) - idx.get(b));
  }
  function move(t, target, after, grp) {
    const i = tabs.indexOf(t);
    if (i < 0) return;
    tabs.splice(i, 1);
    let j = target ? tabs.indexOf(target) : tabs.length;
    if (j < 0) j = tabs.length;
    if (after && target) j++;
    tabs.splice(j, 0, t);
    if (grp === "") {
      delete groups[t.id];
    } else if (grp) {
      groups[t.id] = grp;
      if (!gorder.includes(grp)) gorder.push(grp);
    }
    persist();
    drawCards();
  }
  function setGroup(t, g) {
    if (g) ((groups[t.id] = g), gorder.includes(g) || gorder.push(g));
    else delete groups[t.id];
    // next to the others of its group
    if (g) {
      const last = tabs.filter(x => x !== t && gOf(x) === g).pop();
      if (last) {
        const i = tabs.indexOf(t);
        tabs.splice(i, 1);
        tabs.splice(tabs.indexOf(last) + 1, 0, t);
      }
    }
    persist();
    drawCards();
  }
  function moveGroup(g, target, after) {
    if (g === target || !tabs.some(t => gOf(t) === g)) return;
    const next = LE.moveGroupBlock(tabs, gOf, g, target, after);
    tabs.splice(0, tabs.length, ...next);
    gorder = LE.moveInOrder(gorder, g, target, after);
    persist();
    drawCards();
  }
  function shiftGroup(g, dir) {
    const names = [];
    for (const t of tabs) {
      const x = gOf(t);
      if (x && !names.includes(x)) names.push(x);
    }
    const i = names.indexOf(g),
      o = names[i + dir];
    if (i < 0 || !o) return;
    moveGroup(g, o, dir > 0);
  }
  function newGroupName() {
    let n = 1;
    while (Object.values(groups).includes("Group " + n)) n++;
    return "Group " + n;
  }

  function card(t) {
    const LV = window.ListView,
      title = tabTitle(t),
      where = t.machine ? Machines.sub(t) : short(t.cwd),
      st0 = LV ? LV.state(t) : ["quiet", ""],
      sub = LV ? LV.sub(t, where) : where;
    const d = mk(
      "div",
      "card" +
        (t.kind === "claude" ? " claude" : "") +
        (t === active ? " on" : "") +
        (t.busy ? " busy" : "") +
        (t.done ? " done" : "") +
        (t.asking ? " ask" : "") +
        (gOf(t) ? " grouped" : "") +
        " s-" +
        st0[0],
    );
    d.draggable = true;
    d.dataset.id = t.id;
    const ci = mk("div", "ci");
    ci.innerHTML = svg(sessIcon(t));
    const ct = mk("div", "ct"),
      a = mk("div", "a"),
      st = mk("i", "st");
    let s1;
    if (renaming === t.id) {
      d.draggable = false;
      s1 = mk("input", "tin");
      s1.value = t.custom ? t.name : title;
      setTimeout(() => {
        s1.focus();
        s1.select();
      }, 0);
      const fin = how => {
        if (renaming !== t.id) return;
        renaming = null;
        const r = LE.tabRename(how, s1.value, t.custom ? t.name : title);
        if (r.commit && tabs.includes(t)) {
          t.name = r.name;
          t.custom = r.custom;
          J({ t: "meta", id: t.id, name: t.name });
          sessionRenamed(t);
        }
        if (tabs.includes(t)) refreshTab(t);
        else drawCards();
      };
      s1.onkeydown = e => {
        e.stopPropagation();
        if (e.key === "Enter") {
          e.preventDefault();
          fin("enter");
        } else if (e.key === "Escape") {
          e.preventDefault();
          fin("escape");
        }
      };
      s1.onblur = () => fin("blur");
      s1.onclick = e => e.stopPropagation();
      s1.ondblclick = e => e.stopPropagation();
      s1.ondragstart = e => e.preventDefault();
    } else {
      s1 = mk("span", "", title);
      // Anywhere on the tab, not only on the name: the first click makes the tab active, which moves the name in a narrow strip.
      d.ondblclick = e => {
        if (e.target.closest && e.target.closest(".cx,.cm,.psb")) return;
        e.stopPropagation();
        startRename(t);
      };
    }
    a.append(s1, st);
    const b = mk("div", "b", sub || (LV && LV.get("line") === "none" ? "" : "starting…"));
    ct.append(a, b);
    const mo = mk("button", "cm");
    mo.title = "More actions";
    mo.innerHTML = svg("more");
    const cx = mk("button", "cx", "×");
    cx.title = "Close session";
    cx.setAttribute("aria-label", "Close session");
    if (gOf(t)) d.style.setProperty("--gc", colour(gOf(t)));
    d.append(ci, ct, mo, cx);
    d.title = title + "\n" + (st0[1] ? st0[1] + "\n" : "") + (t.machine ? where : t.cwd || "");
    d.onclick = e => {
      if (e.target === cx) {
        e.stopPropagation();
        askClose([t], () => closeTab(t));
      } else if (e.target.closest(".cm")) {
        e.stopPropagation();
        const r = mo.getBoundingClientRect();
        cardMenu({ clientX: r.left, clientY: r.bottom + 2 }, t);
      } else activate(t);
    };
    d.oncontextmenu = e => {
      e.preventDefault();
      cardMenu(e, t);
    };
    d.onauxclick = e => {
      if (e.button === 1) askClose([t], () => closeTab(t));
    };
    d.ondragstart = e => {
      e.dataTransfer.setData("text/x-chilli-tab", String(t.id));
      e.dataTransfer.effectAllowed = "move";
      d.classList.add("drag");
    };
    d.ondragend = () => {
      d.classList.remove("drag");
      clearMarks();
    };
    d.ondragover = e => {
      if (!isTab(e) || !byHand()) return;
      e.preventDefault();
      const after = isAfter(d, e);
      if (!d.classList.contains(after ? "dropA" : "dropB")) {
        clearMarks();
        d.classList.add(after ? "dropA" : "dropB");
      }
    };
    d.ondrop = e => {
      if (!isTab(e) || !byHand()) return;
      e.preventDefault();
      e.stopPropagation();
      const s = dragged(e);
      if (!s || s === t) {
        clearMarks();
        return;
      }
      const after = isAfter(d, e);
      clearMarks();
      move(s, t, after, gOf(t));
    };
    return d;
  }
  const byHand = () => !window.ListView || ListView.get("arrange") === "mine"; // dragging changes only "My order"
  // in the strip the list runs left to right
  const horiz = () => document.body.classList.contains("tabs-top");
  const isAfter = (el, e) => {
    const r = el.getBoundingClientRect();
    return horiz() ? e.clientX > r.left + r.width / 2 : e.clientY > r.top + r.height / 2;
  };
  const isGrp = e => e.dataTransfer && Array.from(e.dataTransfer.types || []).includes("text/x-chilli-grp");
  const isTab = e => e.dataTransfer && Array.from(e.dataTransfer.types || []).includes("text/x-chilli-tab");
  const dragged = e => byId[+e.dataTransfer.getData("text/x-chilli-tab")];
  function clearMarks() {
    document
      .querySelectorAll("#cards .dropA,#cards .dropB,#cards .dropG")
      .forEach(n => n.classList.remove("dropA", "dropB", "dropG"));
  }

  function header(g, members) {
    const h = mk("div", "ghead" + (collapsed[g] ? " shut" : ""));
    h.style.setProperty("--gc", colour(g));
    const car = mk("span", "gcar", "▾"),
      dot = mk("span", "gdot");
    let name;
    if (editing === g) {
      name = mk("input", "gin");
      name.value = g;
      setTimeout(() => {
        name.focus();
        name.select();
      }, 0);
      const done = how => {
        if (editing !== g) return;
        editing = null;
        const r = LE.groupRename(how, name.value, g, Object.values(groups));
        if (r.commit) {
          const v = r.name;
          for (const k of Object.keys(groups)) if (groups[k] === g) groups[k] = v;
          gorder = gorder.map(x => (x === g ? v : x));
          if (collapsed[g]) {
            collapsed[v] = true;
            delete collapsed[g];
          }
          persist();
        }
        drawCards();
      };
      name.onkeydown = e => {
        e.stopPropagation();
        if (e.key === "Enter") {
          e.preventDefault();
          done("enter");
        } else if (e.key === "Escape") {
          e.preventDefault();
          done("escape");
        }
      };
      name.onblur = () => done("blur");
      name.onclick = e => e.stopPropagation();
      name.ondblclick = e => e.stopPropagation();
      name.onmousedown = e => e.stopPropagation();
    } else name = mk("span", "gname", g);
    const n = mk("span", "gn", String(members.length));
    const busy = members.some(t => t.busy),
      ask = members.some(t => t.asking);
    h.append(car, dot, name, n);
    if (ask) h.classList.add("ask");
    else if (busy) h.classList.add("busy");
    h.draggable = editing !== g;
    h.ondragstart = e => {
      e.dataTransfer.setData("text/x-chilli-grp", g);
      e.dataTransfer.effectAllowed = "move";
      h.classList.add("drag");
    };
    h.ondragend = () => {
      h.classList.remove("drag");
      clearMarks();
    };
    h.onclick = () => {
      collapsed[g] = !collapsed[g];
      persist();
      drawCards();
    };
    h.ondblclick = e => {
      e.preventDefault();
      editing = g;
      drawCards();
    };
    h.oncontextmenu = e => {
      e.preventDefault();
      groupMenu(e, g, members);
    };
    h.ondragover = e => {
      if (isGrp(e)) {
        e.preventDefault();
        clearMarks();
        h.classList.add(isAfter(h, e) ? "dropA" : "dropB");
        return;
      }
      if (!isTab(e)) return;
      e.preventDefault();
      clearMarks();
      h.classList.add("dropG");
    };
    h.ondrop = e => {
      if (isGrp(e)) {
        e.preventDefault();
        e.stopPropagation();
        const src = e.dataTransfer.getData("text/x-chilli-grp"),
          after = isAfter(h, e);
        clearMarks();
        moveGroup(src, g, after);
        return;
      }
      if (!isTab(e)) return;
      e.preventDefault();
      e.stopPropagation();
      const s = dragged(e);
      clearMarks();
      if (!s) return;
      const last = members[members.length - 1];
      move(s, last && last !== s ? last : null, !!last && last !== s, g);
    };
    return h;
  }

  window.drawCards = function () {
    const box = $("#cards");
    if (
      LE.shouldDefer({
        editing: renaming !== null || editing !== null,
        editorInList: !!box.querySelector(".tin,.gin"),
        dragging: listDrag,
        pressed,
      })
    ) {
      pendingDraw = true;
      return;
    }
    pendingDraw = false;
    const q = $("#tq").value.trim().toLowerCase();
    box.textContent = "";
    applyOrder();
    const vis = tabs.filter(t => !q || (tabTitle(t) + " " + short(t.cwd)).toLowerCase().includes(q));
    const secs = window.ListView && ListView.sections(vis);
    if (secs)
      for (const s of secs) {
        const h = mk("div", "ghead sec s-" + s.key);
        h.title = s.tip || s.name;
        h.append(mk("span", "gdot"), mk("span", "gname", s.name), mk("span", "gn", String(s.list.length)));
        box.appendChild(h);
        for (const t of s.list) box.appendChild(card(t));
      }
    const loose = secs ? [] : vis.filter(t => !gOf(t)),
      names = [];
    if (!secs)
      for (const t of vis) {
        const g = gOf(t);
        if (g && !names.includes(g)) names.push(g);
      }
    for (const t of loose) box.appendChild(card(t));
    for (const g of names) {
      const members = vis.filter(t => gOf(t) === g);
      box.appendChild(header(g, members));
      if (!collapsed[g] || q) for (const t of members) box.appendChild(card(t));
    }
    if (!box.children.length) {
      box.appendChild(mk("div", "note", q ? "No matching sessions" : "No sessions"));
    }
    // the empty space below the list: out of the group, to the end
    const z = mk("div", "gtail");
    z.ondragover = e => {
      if (!isTab(e)) return;
      e.preventDefault();
      e.stopPropagation();
      clearMarks();
      z.classList.add("dropG");
    };
    z.ondrop = e => {
      if (!isTab(e)) return;
      e.preventDefault();
      e.stopPropagation();
      const s = dragged(e);
      clearMarks();
      if (s) move(s, null, false, "");
    };
    box.appendChild(z);
  };

  // hexagons have no room for a text box
  function startRename(t) {
    if (document.body.classList.contains("list-hex")) return rename(t);
    renaming = t.id;
    drawCards();
  }
  function menuAdd(m, l, fn, cls) {
    const d = mk("div", cls || "", l);
    d.onclick = () => {
      m.classList.remove("on");
      fn();
    };
    m.appendChild(d);
  }
  function place(m, e, h) {
    m.style.bottom = "";
    m.style.left = Math.min(e.clientX, innerWidth - 240) + "px";
    m.style.top = Math.max(4, Math.min(e.clientY, innerHeight - h)) + "px";
    m.classList.add("on");
  }
  window.cardMenu = function (e, t) {
    const m = $("#menu");
    m.textContent = "";
    menuAdd(m, "Rename", () => startRename(t));
    if (t.custom)
      menuAdd(m, "Reset to Claude's session name", () => {
        t.name = "";
        t.custom = false;
        J({ t: "meta", id: t.id, name: "" });
        refreshTab(t);
      });
    const i = tabs.indexOf(t),
      g = gOf(t);
    if (byHand() && i > 0)
      menuAdd(m, "Move up", () => {
        const o = tabs[i - 1];
        move(t, o, false, gOf(o));
      });
    if (byHand() && i < tabs.length - 1)
      menuAdd(m, "Move down", () => {
        const o = tabs[i + 1];
        move(t, o, true, gOf(o));
      });
    m.appendChild(mk("div", "msep"));
    for (const n of [...new Set(Object.values(groups))]) if (n !== g) menuAdd(m, "Move to " + n, () => setGroup(t, n));
    menuAdd(m, "Move to new group", () => {
      const n = newGroupName();
      editing = n;
      setGroup(t, n);
    });
    if (g) menuAdd(m, "Remove from group", () => setGroup(t, ""));
    m.appendChild(mk("div", "msep"));
    if (t.cwd) menuAdd(m, "Copy folder path", () => J({ t: "copy", text: t.cwd }));
    if (t.cwd) menuAdd(m, osT("Show folder in Windows Explorer"), () => J({ t: "reveal", path: t.cwd }));
    if (window.phoneOpen && !t.machine) menuAdd(m, "Open on phone…", () => phoneOpen(t));
    if (window.queueOpen && !t.machine) menuAdd(m, "Task queue…", () => queueOpen(t));
    menuAdd(m, "Close session", () => askClose([t], () => closeTab(t)), "danger");
    place(m, e, 300);
  };
  function groupMenu(e, g, members) {
    const m = $("#menu");
    m.textContent = "";
    menuAdd(m, "Rename group", () => {
      editing = g;
      drawCards();
    });
    menuAdd(m, "Move group up", () => shiftGroup(g, -1));
    menuAdd(m, "Move group down", () => shiftGroup(g, 1));
    menuAdd(m, collapsed[g] ? "Expand" : "Collapse", () => {
      collapsed[g] = !collapsed[g];
      persist();
      drawCards();
    });
    if (window.paneGroupMenu) paneGroupMenu(m, g, members, (l, fn) => menuAdd(m, l, fn));
    menuAdd(m, "Ungroup all", () => {
      for (const t of members) delete groups[t.id];
      persist();
      drawCards();
    });
    menuAdd(
      m,
      "Close group's sessions",
      () =>
        askClose(members, () => {
          for (const t of members.slice()) closeTab(t);
          persist();
        }),
      "danger",
    );
    place(m, e, 170);
  }
  window.groupSession = setGroup;
  // the same actions for agents (ui-agent.js)
  function renameGroup(g, v) {
    const r = LE.groupRename("enter", v, g, Object.values(groups));
    if (!r.commit) return false;
    for (const k of Object.keys(groups)) if (groups[k] === g) groups[k] = r.name;
    gorder = gorder.map(x => (x === g ? r.name : x));
    if (collapsed[g]) {
      collapsed[r.name] = true;
      delete collapsed[g];
    }
    persist();
    drawCards();
    return true;
  }
  window.TabList = {
    move,
    setGroup,
    renameGroup,
    groupOf: gOf,
    groupNames: () => [...new Set(Object.values(groups))],
    collapsed: () => Object.assign(Object.create(null), collapsed),
  };

  // an icon for every menu entry of the app, chosen by its words
  const AS = { pencil: "edit", x: "close" };
  const MAP = [
    [/new claude|claude session here/i, "claude"],
    [/new shell/i, "term"],
    [/^rename|^edit in/i, "edit"],
    [/^reset/i, "undo"],
    [/^move( group)? up$/i, "moveUp"],
    [/^move( group)? down$/i, "moveDown"],
    [/^delete/i, "trash"],
    [/close splits|out of the split|remove from group|ungroup/i, "minus"],
    [/^close|^remove|^quit|^end |^turn all/i, "close"],
    [/as splits|^split with/i, "grid"],
    [/^split right/i, "splitR"],
    [/^split down/i, "splitD"],
    [/group/i, "layers"],
    [/launcher|settings/i, "gear"],
    [/phone/i, "phone"],
    [/machine/i, "machine"],
    [/queue/i, "list"],
    [/^console/i, "term"],
    [/copy/i, "copy"],
    [/external|default app|^open with|^open in [^cv]/i, "ext"],
    [/add path|attach|add file/i, "clip"],
    [/explorer|finder|folder|reveal|show in/i, "folder"],
    [/^expand/i, "down"],
    [/^collapse/i, "up"],
    [/shell|terminal|powershell|cmd/i, "term"],
    [/image|screenshot/i, "image"],
    [/viewer|^open|preview|view/i, "eye"],
    [/paste/i, "paste"],
    [/find|search|palette/i, "search"],
    [/refresh|reload|again/i, "refresh"],
    [/^new|^add|^\+/i, "plus"],
    [/clear/i, "close"],
  ];
  const iconFor = t => {
    for (const [r, k] of MAP) if (r.test(t)) return k;
    return "";
  };
  function decorate(m) {
    for (const d of m.children) {
      if (d.classList.contains("msep") || d.querySelector(".mi")) continue;
      const t = d.textContent.trim();
      if (!t) continue;
      const f = AS[d.dataset.icon] || d.dataset.icon,
        n = f && P[f] ? f : iconFor(t),
        i = mk("span", "mi");
      i.dataset.n = n;
      i.innerHTML = svg(n);
      d.prepend(i);
    }
  }
  const mm = $("#menu");
  if (mm) new MutationObserver(() => decorate(mm)).observe(mm, { childList: true });
})();
