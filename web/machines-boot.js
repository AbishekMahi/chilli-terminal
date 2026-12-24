// Your own machines (terminals and files over ssh), the part that is always loaded: the list, machine tabs, the explorer and
// viewer of a machine, palette entries. The dialog (machines.js) loads on first use. Window side: app\MachinesHost.cs.
// Text from a machine is only ever set with textContent and cleaned (cleanText).
(function () {
  "use strict";
  const M = window.MPath,
    B = window.PageExtras;
  let LIST = [],
    MISSING = "",
    rid = 1;
  const waits = {},
    online = {},
    hooks = new Set();
  const Jm = (op, o) => J(Object.assign({ t: "mach", op }, o || {}));
  const call = (op, o) =>
    new Promise(res => {
      const r = rid++;
      waits[r] = res;
      Jm(op, Object.assign({ rid: r }, o || {}));
    });
  const get = id => LIST.find(m => m.id === id),
    nameOf = id => {
      const m = get(id);
      return m ? cleanText(m.name, 60) : "";
    };
  const ui = () =>
    window.MachUI ? Promise.resolve(window.MachUI) : loadScript("machines.js").then(() => window.MachUI);
  const changed = () => {
    for (const f of hooks)
      try {
        f();
      } catch (e) {}
  };
  const need = w =>
    ui()
      .then(w)
      .catch(e => toast("Machines could not load: " + e, "err"));
  const openPanel = v => need(u => u.panel(v));

  /* ---------- machine tabs ---------- */
  const WORD = {
    connecting: "connecting…",
    connected: "connected",
    waiting: "connection lost, trying again",
    stopped: "not connected",
    blocked: "blocked: identity changed",
    ended: "ended",
  };
  function saveTabs() {
    store.set(
      "machTabs",
      tabs
        .filter(t => t.machine && !t.ended)
        .map(t => ({ mid: t.machine.mid, slot: t.machine.slot, name: t.custom ? t.name : "" })),
    );
  }
  function open(t) {
    t.machine.state = "connecting";
    t.lost = "";
    Jm("open", { id: t.id, mid: t.machine.mid, slot: t.machine.slot, cols: t.term.cols, rows: t.term.rows });
  }
  function newMachineTab(mid, o) {
    o = o || {};
    const m = get(mid);
    if (!m) return null;
    const t = newTab("machine", {
      id: M.nextId(tabs.map(t => t.id)),
      machine: { mid, slot: o.slot || M.slot(), state: "stopped", tmux: m.tmux === "yes" },
      name: o.name || m.name,
      hard: !!o.name,
      background: !!o.background,
    });
    saveTabs();
    return t;
  }
  async function terminal(mid, slot) {
    const m = get(mid);
    if (!m) return;
    if (m.access === "folders") return toast(m.name + " is set to files only");
    if (m.key === "chilli" && !m.hasKey) return openPanel({ setup: mid });
    const have = slot && tabs.find(t => t.machine && t.machine.slot === slot && !t.ended);
    if (have) return activate(have);
    // once per machine: is tmux there?
    if (!m.tmux) {
      toast("Connecting to " + m.name + "…");
      const r = await call("check", { mid });
      if (r.error) return fail(mid, r);
    }
    newMachineTab(mid, { slot });
  }
  async function files(mid) {
    const m = get(mid);
    if (!m) return;
    if (m.key === "chilli" && !m.hasKey) return openPanel({ setup: mid });
    toast("Connecting to " + m.name + "…");
    const r = await call("home", { mid });
    if (r.error) return fail(mid, r);
    openFolder(r.data.path);
    const t = active;
    if (t && t.machine && t.machine.mid === mid) t.machine.root = r.data.path;
  }
  function fail(mid, r) {
    if (r.kind === "changed") return need(u => u.changed(mid, r.error));
    if (r.kind !== "cancelled") toast(r.error, "err");
  }
  const note = (t, s, col) => t.term.write("\r\n\x1b[" + (col || 2) + "m" + cleanText(s, 400) + "\x1b[0m\r\n");
  function state(o) {
    const t = byId[o.id];
    if (!t || !t.machine) return;
    const x = t.machine,
      was = x.state;
    x.state = o.state;
    if (o.state === "connected") t.lost = "";
    const m = get(x.mid);
    if (m && m.tmux) x.tmux = m.tmux === "yes";
    if ((o.state === "waiting" && was !== "waiting" && was !== "connecting") || (o.state === "waiting" && !x.told)) {
      x.told = true;
      flushHold(t);
      t.term.write(M.RESET);
      note(
        t,
        o.text +
          (x.tmux
            ? " Your work keeps running there (tmux)."
            : " What was running there has ended (no tmux on that machine).") +
          " Trying again…",
        33,
      );
      lost(
        t,
        "Connection lost. Chilli tries again." +
          (x.tmux ? " Your work keeps running there." : " What ran there has ended."),
      );
    } else if (o.state === "connected") {
      x.told = false;
      if (o.text === "again" && !x.tmux) note(t, "Connected again. This is a new shell.", 32);
      else if (!o.text && !x.tmux)
        note(t, "tmux is not installed on this machine: if the connection drops, what runs here ends.", 33);
    } else if (o.state === "stopped" || o.state === "blocked") {
      x.told = false;
      flushHold(t);
      t.term.write(M.RESET);
      note(
        t,
        o.text + (o.state === "blocked" ? " Open Machines to look at it." : " Press Enter to connect again."),
        31,
      );
      const byYou = o.state === "stopped" && o.text === "Disconnected."; // you locked or removed the machine
      if (byYou) quiet(t);
      else lost(t, o.text);
      if (o.state === "blocked") need(u => u.changed(x.mid, o.text));
    } else if (o.state === "ended") {
      t.ended = true;
      t.code = 0;
      t.endAt = Date.now();
      quiet(t);
      agentEnded(t);
      t.term.write(M.RESET + "\r\n\x1b[2m[ended - press Enter to close]\x1b[0m");
      saveTabs();
    }
    drawCards();
    NeedsYou.changed();
    if (t === active) exSync();
  }
  // what the "Needs you" list knows about a machine tab: not connected or ended. It offers "Open session" there, nothing else
  function quiet(t) {
    clearTimeout(t.attnT);
    t.asking = t.busy = false;
    t.attnSig = "";
    t.lost = "";
  }
  function lost(t, text) {
    quiet(t);
    t.lost = cleanText(text, 300);
    t.stopAt = Date.now();
    agentEnded(t);
  }
  // keys in a tab that is not connected: only Enter does something
  function key(t, d) {
    const s = t.machine.state;
    if (s === "connected" || s === "connecting") return false;
    if (/^[\r\n]$/.test(d) && s !== "ended") open(t);
    return true;
  }
  function sub(t) {
    const m = get(t.machine.mid);
    return (WORD[t.machine.state] || "") + (m ? " · " + cleanText(m.address, 80) : "");
  }
  function askClose(list, go) {
    const t = list.find(t => t.machine && !t.ended);
    const end = tm => {
      for (const x of tm) Jm("end", { mid: x.machine.mid, slot: x.machine.slot, rid: 0 });
    };
    const tm = list.filter(t => t.machine && !t.ended && t.machine.tmux && t.machine.state === "connected");
    if (list.length === 1 && tm.length)
      return choose(
        "Close this session?",
        "“" +
          tabTitle(t) +
          "” runs on " +
          nameOf(t.machine.mid) +
          ". It can keep running there; Machines > Check lists it, so you can open it again.",
        [
          ["Cancel", null],
          [
            "End it there",
            "danger",
            () => {
              end(tm);
              go();
            },
          ],
          ["Close, keep it running", "go", go],
        ],
      );
    choose(
      list.length > 1 ? "Close " + list.length + " sessions?" : "Close this session?",
      list.length > 1
        ? "Programs running in them are stopped. Sessions on machines with tmux keep running there."
        : "What runs in “" + tabTitle(t) + "” on " + nameOf(t.machine.mid) + " is stopped.",
      [
        ["Cancel", null],
        ["Close", "danger", go],
      ],
    );
  }
  function restore() {
    const saved = M.cleanTabs(store.get("machTabs", []));
    Jm("tabs", { ids: tabs.filter(t => t.machine).map(t => t.id) });
    if (tabs.some(t => t.machine)) return;
    for (const x of saved)
      if (get(x.mid)) {
        const t = newMachineTab(x.mid, { slot: x.slot, name: x.name, background: true });
        note(t, "Press Enter to connect to " + nameOf(x.mid) + " again.");
      }
    saveTabs();
    // only machine tabs came back: show one, not the start page over nothing; it does not connect by itself
    if (!active && tabs.length) activate(tabs[0]);
  }

  // a closed machine tab leaves none of its text behind in the notifications
  function closed(t) {
    for (let i = NOTIFS.length - 1; i >= 0; i--)
      if (NOTIFS[i].id === t.id) {
        if (NOTIFS[i].un) unread = Math.max(0, unread - 1);
        NOTIFS.splice(i, 1);
      }
    drawBell();
    if ($("#np").classList.contains("on")) drawNP();
    $("#toast").classList.remove("on");
    saveTabs();
  }

  /* ---------- the explorer and the viewer ---------- */
  function rowMenu(e, p, isDir) {
    const m = $("#menu");
    m.textContent = "";
    const add = (l, fn) => {
      const d = document.createElement("div");
      d.textContent = l;
      d.onclick = () => {
        m.classList.remove("on");
        fn();
      };
      m.appendChild(d);
    };
    if (isDir) add("Upload files here…", () => Jm("upload", { path: p }));
    else {
      add("Open in viewer", () => {
        V.edit.delete(p);
        openFile(p);
      });
      add("Open in Chilli editor", () => editFile(p));
      add("Download…", () => Jm("download", { path: p }));
    }
    add("Copy path", () => {
      navigator.clipboard.writeText(M.parse(p).path);
      toast("Path copied", "ok");
    });
    m.style.bottom = "";
    m.style.left = Math.max(4, Math.min(e.clientX, innerWidth - 220)) + "px";
    m.style.top = Math.max(4, Math.min(e.clientY, innerHeight - 150)) + "px";
    m.classList.add("on");
  }
  function rootButtons(rr) {
    const mk = (t, tip, fn) => {
      const b = document.createElement("button");
      b.className = "at";
      b.type = "button";
      b.textContent = t;
      b.title = tip;
      b.style.cssText = "opacity:1;min-height:24px;font-size:11px";
      b.onclick = e => {
        e.stopPropagation();
        fn();
      };
      rr.appendChild(b);
    };
    const p = EX.root;
    if (M.parse(p).path !== "/") mk("Up", "Open the folder above", () => openFolder(M.dir(p)));
    mk("Upload", "Upload files into this folder", () => Jm("upload", { path: p }));
  }
  // the explorer of a machine tab: never connects by itself just because the tab was clicked
  function emptyRoot(b) {
    const t = active,
      p = exRoot(),
      far = M.is(p) && M.parse(p).mid,
      mid = far || (t && t.machine && t.machine.mid);
    if (!mid) return false;
    const n = document.createElement("div");
    n.className = "note";
    const x = document.createElement("button");
    x.className = "pill";
    x.type = "button";
    x.textContent = "Show files of " + nameOf(mid);
    x.style.cssText = "white-space:normal;max-width:100%";
    x.onclick = () => (far ? openFolder(p) : files(mid));
    n.appendChild(x);
    b.appendChild(n);
    return true;
  }
  function binCard(b, o) {
    const n = document.createElement("div");
    n.className = "vn";
    n.textContent =
      o.kind === "big"
        ? "This file is large (" + (o.size / 1048576).toFixed(1) + " MB). Download it to open it."
        : o.why || "Download this file to open it.";
    const d = document.createElement("button");
    d.className = "pill go";
    d.type = "button";
    d.textContent = "Download…";
    d.style.marginTop = "8px";
    d.onclick = () => Jm("download", { path: o.path });
    b.append(n, d);
  }
  function askCard(b, o) {
    const n = document.createElement("div");
    n.className = "vn";
    n.textContent = "Chilli is not connected to " + nameOf(M.parse(o.path).mid) + " right now.";
    const d = document.createElement("button");
    d.className = "pill go";
    d.type = "button";
    d.textContent = "Connect and open";
    d.style.marginTop = "8px";
    d.onclick = () => selectFile(o.path, V.line);
    b.append(n, d);
  }
  let bar = null;
  function progress(o) {
    if (o.end) {
      if (bar) {
        bar.remove();
        bar = null;
      }
      toast(o.text, o.ok ? "ok" : "err");
      return;
    }
    if (!bar) {
      bar = document.createElement("div");
      bar.id = "machBar";
      bar.setAttribute("role", "status");
      bar.style.cssText =
        "position:fixed;right:12px;bottom:40px;z-index:30;display:flex;gap:10px;align-items:center;max-width:calc(100vw - 24px);background:var(--panel);color:var(--fg);border:1px solid var(--line2);border-radius:8px;padding:8px 12px;font:12px Inter,sans-serif";
      const s = document.createElement("span");
      s.style.cssText = "overflow:hidden;text-overflow:ellipsis;white-space:nowrap";
      const x = document.createElement("button");
      x.className = "pill";
      x.type = "button";
      x.textContent = "Stop";
      x.onclick = () => Jm("stop");
      bar.append(s, x);
      document.body.appendChild(bar);
    }
    bar.firstChild.textContent =
      cleanText(o.text, 80) +
      (o.total > 0
        ? " · " + Math.min(100, Math.floor((o.done / o.total) * 100)) + "%"
        : o.done
          ? " · " + (o.done / 1048576).toFixed(1) + " MB"
          : "");
  }
  // files of this computer dropped on the explorer while it shows a machine
  document.addEventListener(
    "drop",
    e => {
      if (!M.is(EX.root) || !e.target.closest || !e.target.closest("#exp") || !e.dataTransfer.files.length) return;
      e.preventDefault();
      e.stopPropagation();
      dragN = 0;
      $("#main").classList.remove("drop");
      chrome.webview.postMessageWithAdditionalObjects("U0\n" + EX.root, e.dataTransfer.files);
    },
    true,
  );

  /* ---------- messages ---------- */
  let first = true,
    sessionsIn = false;
  const tryRestore = () => {
    if (first && sessionsIn && LIST.got) {
      first = false;
      restore();
    }
  };
  B.routes.mach = o => {
    switch (o.op) {
      case "list":
        LIST = o.machines || [];
        LIST.got = true;
        MISSING = o.missing || "";
        changed();
        tryRestore();
        drawCards();
        break;
      case "done": {
        const w = waits[o.rid];
        if (w) {
          delete waits[o.rid];
          w(o);
        }
        break;
      }
      case "online":
        online[o.mid] = o.online;
        changed();
        break;
      case "ask":
        need(u => u.ask(o));
        break;
      case "askGone":
        if (window.MachUI) MachUI.askGone(o.rid);
        break;
      case "state":
        state(o);
        break;
      case "progress":
        progress(o);
        break;
      case "refresh":
        if (EX.cache[o.path]) exLoad(o.path);
        break;
    }
  };
  const route0 = window.route;
  window.route = function (o) {
    const r = route0.apply(this, arguments);
    if (o && o.t === "sessions") {
      sessionsIn = true;
      tryRestore();
    }
    return r;
  };
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    L.push({ label: "Machines…", hint: "your servers and laptops", fn: () => openPanel() });
    for (const m of LIST.slice(0, 30)) {
      if (m.access !== "folders")
        L.push({
          label: "Machine: terminal on " + nameOf(m.id),
          hint: cleanText(m.address, 80),
          fn: () => terminal(m.id),
        });
      L.push({ label: "Machine: files on " + nameOf(m.id), hint: cleanText(m.address, 80), fn: () => files(m.id) });
    }
    return L;
  };
  window.Machines = {
    list: () => LIST,
    missing: () => MISSING,
    online,
    hooks,
    get,
    nameOf,
    call,
    send: Jm,
    openPanel,
    terminal,
    files,
    fail,
    open,
    key,
    sub,
    askClose,
    rowMenu,
    rootButtons,
    emptyRoot,
    binCard,
    askCard,
    closed,
    show: p => M.show(p, nameOf),
    // something of a machine is on screen (or a click away): agents get no picture of the window
    visible: () =>
      !!(EX.pin && M.is(EX.pin.path) && (EX.pin.tab == null || byId[EX.pin.tab])) ||
      tabs.some(t => t.machine) ||
      M.is(EX.root) ||
      !!bar ||
      ($("#toast").classList.contains("on") &&
        LIST.some(m => $("#toast").textContent.includes(cleanText(m.name, 60)))) ||
      NOTIFS.some(n => n.id >= M.ID_BASE) ||
      V.tabs.some(M.is) ||
      tabs.some(t => t.vs && t.vs.tabs.some(M.is)) ||
      !!document.querySelector(".b5dlg.mach"),
  };
  // Settings > Machines: one of the main pages (settings.js MAIN). The work itself happens in the Machines dialog
  if (window.settingsSections && !settingsSections.some(s => s[0] === "machines")) {
    settingsSections.splice(
      Math.max(
        0,
        settingsSections.findIndex(s => s[0] === "keys"),
      ),
      0,
      ["machines", "Machines"],
    );
    settingsPages.machines = () => {
      const w = document.createElement("div"),
        add = (tag, cls, t) => {
          const n = document.createElement(tag);
          if (cls) n.className = cls;
          n.textContent = t;
          w.append(n);
          return n;
        };
      add("h3", "", "Machines");
      add(
        "p",
        "note",
        "Terminals and files on your own servers and laptops. The connection goes straight there: no account, nobody in between.",
      );
      if (!LIST.length) add("p", "note", "No machines yet.");
      for (const m of LIST) {
        const r = add("div", "sr", ""),
          x = document.createElement("div"),
          n = document.createElement("b"),
          a = document.createElement("small");
        x.className = "stx";
        n.textContent = nameOf(m.id);
        a.textContent = cleanText(m.address, 120) + (m.connected ? " · connected" : "");
        a.style.overflowWrap = "anywhere";
        x.append(n, a);
        r.append(x);
      }
      const go = (t, o, cls) => {
        const b = document.createElement("button");
        b.type = "button";
        b.className = "pill" + (cls || "");
        b.textContent = t;
        b.style.margin = "12px 8px 0 0";
        b.onclick = () => {
          closeOverlays();
          document.querySelector("#set").classList.remove("on");
          openPanel(o);
        };
        w.append(b);
      };
      go("Add machine…", { add: true }, " go");
      if (LIST.length) go("Manage machines…");
      return w;
    };
  }
  Jm("list");
})();
