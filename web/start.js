/* Home, the start page (open sessions, then folder and agent, command or plain shell), its title bar button, the card for an agent that is not installed, and the
   "Finish update" chip. Window side: app/StartHost.cs. Shown when Chilli opens with nothing running, unless "startPage" is
   false in config.json. Load after feat-split.js and launchers.js: it wraps their route and plusMenu. */
(function () {
  "use strict";
  const PROMPT_MS = 250, // how often a new shell is asked whether its prompt is there
    PROMPT_TRIES = 240,
    HOME_SESSIONS = 8; // more than this and the page stops being quick to read
  const el = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt != null) e.textContent = txt;
    return e;
  };
  const btn = (cls, txt, fn, title) => {
    const b = el("button", cls, txt);
    b.type = "button";
    b.onclick = fn;
    if (title) b.title = title;
    return b;
  };
  // the makers' own install commands for Windows PowerShell (checked on their pages 2026-12-23)
  const AG = {
    claude: {
      name: "Claude Code",
      cmd: "irm https://claude.ai/install.ps1 | iex",
      url: "https://code.claude.com/docs/en/setup",
      by: "Anthropic",
      note: "Claude Code asks you to sign in to your own Claude account the first time.",
    },
    codex: {
      name: "Codex",
      cmd: 'powershell -ExecutionPolicy ByPass -c "irm https://chatgpt.com/codex/install.ps1 | iex"',
      url: "https://developers.openai.com/codex",
      by: "OpenAI",
      note: "Codex asks you to sign in to your own OpenAI account the first time.",
    },
    opencode: {
      name: "OpenCode",
      cmd: "npm install -g @opencode/cli",
      url: "https://opencode.ai/docs/",
      by: "OpenCode",
      npm: true,
      note: "OpenCode asks which AI provider you want to use the first time.",
    },
  };
  if (Os.mac) {
    AG.claude.cmd = "curl -fsSL https://claude.ai/install.sh | bash";
    AG.codex.cmd = "curl -fsSL https://chatgpt.com/codex/install.sh | sh";
  }
  const NAME = a => (a === "shell" ? "Plain shell" : AG[a] ? AG[a].name : "Command");
  let info = null,
    box = null,
    openInstall = "",
    wanted = "",
    pendingGo = null,
    errText = "",
    cmdText = "",
    scanning = false,
    drawn = "", // what the open sessions part shows now
    held = false, // a row is pressed: redrawing it would lose the click
    lastFocus = "";

  /* ---------- recent folders ---------- */
  const recents = () => {
    const v = store.get("recents", []);
    return Array.isArray(v) ? v.filter(r => r && typeof r.p === "string" && isLocalDrivePath(r.p)) : [];
  };
  const same = (a, b) => Os.slashEnd(a).toLowerCase() === Os.slashEnd(b).toLowerCase();
  function remember(p, a, c) {
    if (!p || !isLocalDrivePath(p) || (HOME && same(p, HOME))) return;
    store.set("recents", [{ p, a, c: c || "" }, ...recents().filter(r => !same(r.p, p))].slice(0, 8));
  }

  /* ---------- starting ---------- */
  function launch(a, cwd, typed) {
    close(true);
    const NT = window.openNew || newTab;
    if (a === "claude") return NT("claude", { cwd });
    if (a === "shell") return NT("shell", { cwd });
    if (AG[a]) return NT("shell", { cwd, name: AG[a].name, agent: a });
    return NT("shell", { cwd, name: cleanText(typed.trim().split(/\s+/)[0], 60), typed });
  }
  // the folder is checked by the window first; no folder yet = ask for one, then go on
  function go(a, typed) {
    errText = "";
    const p = wanted.trim();
    if (AG[a] && info && !found(a)) {
      openInstall = openInstall === a ? "" : a;
      draw();
      const ib = box && box.querySelector(".sinst button");
      if (ib) ib.focus();
      return;
    }
    if (a === "typed" && !(typed || "").trim()) {
      errText = "Type a command first, for example: aider";
      draw("#stCmd");
      return;
    }
    pendingGo = { a, typed };
    if (!p) {
      if (a === "shell") {
        pendingGo = null;
        return launch(a, "");
      }
      J({ t: "start", op: "pick", path: "", go: a });
      return;
    }
    J({ t: "start", op: "folder", path: p, go: a });
  }
  function onFolder(o) {
    const g = pendingGo;
    pendingGo = null;
    if (o.cancelled) return;
    if (!o.ok) {
      errText = o.path ? "This folder does not exist: " + o.path + ". Choose another one." : "Choose a folder first.";
      draw("#stPath");
      return;
    }
    wanted = o.path;
    errText = "";
    if (o.go && g && g.a === o.go) return launch(g.a, o.path, g.typed);
    draw("#stPath");
  }
  const found = a => {
    const x = info && info.agents.find(i => i.id === a);
    return !!(x && x.found);
  };
  function scan() {
    scanning = true;
    J({ t: "start", op: "scan", folders: recents().map(r => r.p) });
  }

  /* ---------- how to install (start page and the card in a session) ---------- */
  function installInfo(a, opts) {
    const g = AG[a],
      w = el("div", "sinst");
    w.append(
      el(
        "p",
        "",
        g.npm && info && !info.npm
          ? "Install Node.js first, because " +
              g.name +
              " is installed with its npm command. Then run this command from " +
              g.by +
              ":"
          : "Run this command from " + g.by + " once:",
      ),
    );
    const row = el("div", "scmd"),
      code = el("code", "", g.cmd);
    row.append(
      code,
      btn(
        "pill",
        "Copy",
        () => {
          navigator.clipboard
            .writeText(g.cmd)
            .then(() => toast("Copied", "ok"))
            .catch(() => J({ t: "copy", text: g.cmd }));
        },
        "Copy the install command",
      ),
    );
    w.append(row);
    const acts = el("div", "sacts");
    acts.append(
      btn(
        "pill" + (opts.retry ? "" : " go"),
        "Open a shell with this command",
        () => typeInShell(g.cmd, opts.cwd || ""),
        "The command is typed for you. Nothing runs until you press Enter.",
      ),
    );
    if (g.npm && info && !info.npm)
      acts.append(
        btn(
          "pill",
          "Node.js website",
          () => window.open("https://nodejs.org/en/download", "_blank"),
          "Opens in your browser",
        ),
      );
    acts.append(
      btn(
        "pill",
        "Installation guide",
        () => window.open(g.url, "_blank"),
        "Opens " + g.by + "'s page in your browser",
      ),
    );
    w.append(acts, el("p", "snote", g.note));
    return w;
  }
  // a new shell with the command typed but NOT sent: the user reads it and presses Enter
  function typeInShell(cmd, cwd, hint) {
    close(true);
    const t = newTab("shell", { cwd, name: "Install" });
    let n = 0;
    const iv = setInterval(() => {
      if (!tabs.includes(t) || ++n > PROMPT_TRIES) {
        clearInterval(iv);
        return;
      }
      const b = t.term.buffer.active;
      let s = "";
      for (let i = 0; i <= b.baseY + b.cursorY; i++) {
        const l = b.getLine(i);
        if (l) s = l.translateToString(true) || s;
      }
      // ›, \ue0b0 and "╰─ ❯": the prompt styles of Chilli
      if (!(Os.mac ? /[>$#%❯➜›\ue0b0]\s*$/ : /(?:[>$#›\ue0b0]|╰─\u00a0❯)\s*$/).test(s)) return;
      clearInterval(iv);
      setTimeout(() => {
        if (window.uiOwnerData) uiOwnerData(t, cmd); // counts as unsent text of the user: no agent may press Enter on it
        post("I" + t.id + "\n" + cmd);
        toast(hint || "Press Enter to run the command. Come back when it is done.", "");
      }, PROMPT_MS);
    }, PROMPT_MS);
  }

  /* ---------- open sessions ---------- */
  const agentOf = t => {
    const exe = cleanText(String(t.agentExe || "").replace(/\.exe$/i, ""), 40),
      id = t.kind === "claude" ? "claude" : exe.toLowerCase() || (t.newMsg && t.newMsg.agent) || "";
    return Object.hasOwn(AG, id) ? AG[id].name : exe || "Shell";
  };
  const folderOf = t =>
    t.machine
      ? [cleanText(Machines.nameOf(t.machine.mid), 80), short(t.cwd)].filter(Boolean).join(" · ")
      : short(t.cwd) || "~";
  const RANK = { need: 0, work: 1 };
  function sessionRows() {
    return tabs
      .map(t => {
        const [key, word] = ListView.state(t);
        return { id: t.id, key, word, name: tabTitle(t), folder: folderOf(t), agent: agentOf(t), icon: sessIcon(t) };
      })
      .sort((a, b) => (RANK[a.key] ?? 2) - (RANK[b.key] ?? 2));
  }
  function showAll() {
    const at = document.body.classList.contains("tabs-top");
    close(true);
    if (at) return openPalette(); // the strip cannot show them all at once
    showSide = true; // not saved: this is one look, not a new choice
    if (NARROW()) showExp = false;
    applyLayout();
    $("#tq").focus();
  }
  function drawSessions() {
    const part = box && box.querySelector("#homeSes");
    if (!part) return;
    const rows = sessionRows(),
      sig = JSON.stringify([rows.slice(0, HOME_SESSIONS), rows.length]);
    if (sig === drawn && part.firstChild) return;
    drawn = sig;
    const at = document.activeElement,
      had = at && part.contains(at) ? focusKey(at) : "";
    part.textContent = "";
    if (!rows.length) return;
    const h = el("h2", "sl", "Open sessions"),
      list = el("div", "srec");
    part.append(h, list);
    for (const r of rows.slice(0, HOME_SESSIONS)) {
      const b = btn(
        "sses s-" + r.key,
        "",
        () => {
          const t = byId[r.id];
          if (t) activate(t);
        },
        r.name + "\n" + r.folder,
      );
      b.dataset.s = r.id;
      const ic = el("span", "sic"),
        tx = el("span", "stx");
      ic.innerHTML = svg(r.icon);
      tx.append(el("b", "", r.name), el("small", "", r.agent + " · " + r.folder));
      b.append(ic, tx, el("span", "sstate", r.word));
      list.append(b);
    }
    if (rows.length > HOME_SESSIONS) {
      const all = btn("slink", "Show all " + rows.length + " sessions", showAll);
      all.id = "stAll";
      part.append(all);
    }
    if (had) (part.querySelector(had) || part.querySelector("button")).focus();
  }
  // only while somebody can see it
  function refresh() {
    if (isOpen() && !document.hidden && !held) drawSessions();
  }
  const focusKey = f =>
    f.id
      ? "#" + f.id
      : f.dataset.a
        ? '.sag[data-a="' + f.dataset.a + '"]'
        : f.dataset.s
          ? '.sses[data-s="' + f.dataset.s + '"]'
          : f.dataset.l
            ? '[data-l="' + f.dataset.l + '"]'
            : "";
  // the places that have their own page: Home only links to them
  function links() {
    const nav = el("nav", "slinks");
    nav.setAttribute("aria-label", "More places");
    const add = (id, text, fn, title) => {
      const b = btn("slink", text, fn, title);
      b.dataset.l = id;
      nav.append(b);
    };
    if (window.localModels && localModels.models) {
      add("chat", "Chat with a local model", () => localModels.chat({ fresh: true }));
      add("models", "Local models", () => localModels.models());
    }
    if (window.settingsSections && settingsSections.some(s => s[0] === "remote"))
      add("phone", "Phone", () => openSettings("remote"));
    add("settings", "Settings", () => openSettings());
    add("help", "Help", () => openHelp(), "Features and how to use them (" + keyName(CFG.keys.help || "f1") + ")");
    return nav;
  }

  /* ---------- the page ---------- */
  function draw(focus) {
    if (!box) return;
    const keep = box.scrollTop;
    box.textContent = "";
    const c = el("div", "sbox");
    if (tabs.length) {
      const x = btn("ib sclose", "", () => close(), "Back to the session (Esc)");
      x.setAttribute("aria-label", "Close Home");
      x.innerHTML = svg("close");
      c.append(x);
    }
    const ses = el("section", "");
    ses.id = "homeSes";
    ses.onpointerdown = () => {
      held = true;
    };
    c.append(
      el("h1", "", "Home"),
      ses,
      el("h2", "sl", "Start"),
      el(
        "p",
        "slead",
        "Pick a folder, then start your AI agent in it. Sessions keep running when you close the window.",
      ),
    );
    // 1 folder
    const l1 = el("label", "sl", "1  Folder");
    l1.htmlFor = "stPath";
    c.append(l1);
    const fr = el("div", "sfolder"),
      inp = el("input", "");
    inp.id = "stPath";
    inp.type = "text";
    inp.spellcheck = false;
    inp.placeholder = "The folder of your project";
    inp.value = wanted;
    inp.title = wanted;
    inp.oninput = () => {
      wanted = inp.value;
    };
    inp.onkeydown = e => {
      e.stopPropagation();
      if (e.key === "Enter") {
        e.preventDefault();
        pendingGo = null;
        J({ t: "start", op: "folder", path: wanted, go: "" });
      } else if (e.key === "Escape" && tabs.length) close();
    };
    const br = btn("pill" + (wanted ? "" : " go"), "Choose folder…", () => {
      pendingGo = null;
      J({ t: "start", op: "pick", path: wanted, go: "" });
    });
    br.id = "stPick";
    fr.append(inp, br);
    c.append(fr);
    if (errText) {
      const e = el("p", "serr", errText);
      e.setAttribute("role", "alert");
      c.append(e);
    }
    // 2 what to start
    c.append(el("div", "sl", "2  Agent or shell"));
    const g = el("div", "sgrid");
    for (const a of ["claude", "codex", "opencode", "shell"]) {
      const ok = a === "shell" || !info || found(a),
        b = btn("sag" + (ok ? "" : " off"), "", () => go(a));
      b.dataset.a = a;
      const ic = el("span", "sic");
      ic.innerHTML = svg(a === "shell" ? "term" : P[a] ? a : "agent");
      const tx = el("span", "stx");
      tx.append(
        el("b", "", NAME(a)),
        el(
          "small",
          "",
          a === "shell"
            ? osT("PowerShell, no agent")
            : !info
              ? "Looking for it…"
              : ok
                ? "Ready"
                : "Not installed. How to get it",
        ),
      );
      b.append(ic, tx);
      if (!ok) b.setAttribute("aria-expanded", openInstall === a ? "true" : "false");
      g.append(b);
    }
    const lb = btn("sag slocal", "", () => localModels.open()),
      li = el("span", "sic"),
      lt = el("span", "stx");
    li.innerHTML = svg("local");
    lt.append(
      el("b", "", "Local model"),
      el(
        "small",
        "",
        "An agent with a model that runs on this computer, built in or from Ollama, LM Studio or llama.cpp",
      ),
    );
    lb.append(li, lt);
    g.append(lb);
    c.append(g);
    if (info && openInstall && !found(openInstall)) {
      const w = installInfo(openInstall, { cwd: "" });
      w.querySelector(".sacts").append(
        btn("pill", "Check again", () => {
          scan();
          toast("Looking for " + NAME(openInstall) + "…", "");
        }),
      );
      c.append(w);
    } else if (info && !info.agents.some(x => x.found))
      c.append(el("p", "snote", osT("No agent was found on this PC. Choose one above to see how to install it.")));
    const cr = el("form", "sfolder"),
      ci = el("input", "");
    ci.id = "stCmd";
    ci.type = "text";
    ci.spellcheck = false;
    ci.placeholder = "Another agent or command, e.g. aider";
    ci.setAttribute("aria-label", "Another agent or command");
    ci.value = cmdText;
    ci.oninput = () => {
      cmdText = ci.value;
    };
    ci.onkeydown = e => {
      e.stopPropagation();
      if (e.key === "Escape" && tabs.length) close();
    };
    const cb = btn("pill", "Start command", null);
    cb.type = "submit";
    cr.onsubmit = e => {
      e.preventDefault();
      go("typed", cmdText);
    };
    cr.append(ci, cb);
    c.append(cr);
    // recent folders that still exist
    const ok = info ? new Set(info.folders.map(f => f.toLowerCase())) : null,
      R = recents().filter(r => ok && ok.has(r.p.toLowerCase()));
    if (R.length) {
      c.append(el("h2", "sl", "Recent folders"));
      const list = el("div", "srec");
      for (const r of R) {
        const row = el("div", "srow"),
          a = r.a === "typed" && r.c ? r.c.split(/\s+/)[0] : NAME(r.a);
        const b = btn(
          "sgo",
          "",
          () => {
            wanted = r.p;
            go(AG[r.a] || r.a === "shell" || r.a === "typed" ? r.a : "shell", r.c);
          },
          "Start " + a + " in " + r.p,
        );
        b.append(el("b", "", leaf(r.p)), el("small", "", short(r.p)), el("i", "", a));
        const x = btn(
          "ib",
          "",
          () => {
            store.set(
              "recents",
              recents().filter(q => q.p !== r.p),
            );
            draw();
          },
          "Remove from this list",
        );
        x.setAttribute("aria-label", "Remove " + leaf(r.p) + " from this list");
        x.innerHTML = svg("close");
        row.append(b, x);
        list.append(row);
      }
      c.append(list);
    }
    const setup = window.browserSetup && browserSetup();
    if (setup) c.append(setup);
    c.append(links());
    // foot
    const f = el("div", "sfoot"),
      lab = el("label", ""),
      ck = el("input", "");
    ck.type = "checkbox";
    ck.checked = CFG.startPage !== false;
    ck.onchange = () => setPrefExt("startPage", ck.checked);
    lab.append(ck, el("span", "", "Show this page when Chilli opens with no session"));
    f.append(
      lab,
      btn("slink", "Learn by doing: 2 minute tour", () =>
        withHelp()
          .then(P => P.tour(true))
          .catch(() => {}),
      ),
    );
    c.append(f);
    box.append(c);
    drawn = "";
    drawSessions();
    box.scrollTop = keep;
    if (focus) {
      const q = box.querySelector(focus);
      if (q) q.focus();
    }
  }
  const press = on => {
    const b = $("#bHome");
    if (!b) return;
    b.classList.toggle("on", on);
    b.setAttribute("aria-pressed", String(on));
  };
  function open(opts) {
    if (window.ChatUI) ChatUI.close(true);
    if (!box) {
      box = el("div");
      box.id = "start";
      box.setAttribute("role", "region");
      box.setAttribute("aria-label", "Home");
      $("#main").append(box);
      box.addEventListener("mousedown", e => e.stopPropagation());
      document.addEventListener(
        "keydown",
        e => {
          if (
            e.key === "Escape" &&
            isOpen() &&
            tabs.length &&
            !$("#cfm") &&
            !$("#pal.on") &&
            (e.target === document.body ||
              e.target === $("#bHome") ||
              box.contains(e.target) ||
              termsEl.contains(e.target))
          ) {
            e.preventDefault();
            e.stopPropagation();
            close();
          }
        },
        true,
      );
      // coming back to the window focuses the terminal (app.js): never type into a session that is hidden under this page
      document.addEventListener("focusin", e => {
        if (!isOpen()) return;
        if (box.contains(e.target)) lastFocus = focusKey(e.target) || lastFocus;
        else if (termsEl.contains(e.target)) {
          // back to where the user was, for example after closing Settings from here
          const q = (lastFocus && box.querySelector(lastFocus)) || box.querySelector("#stPath");
          if (q) q.focus();
        }
      });
      for (const type of ["pointerup", "pointercancel"])
        document.addEventListener(type, () => {
          if (!held) return;
          held = false;
          setTimeout(refresh, 0); // after the click
        });
      document.addEventListener("visibilitychange", refresh);
    }
    errText = "";
    openInstall = "";
    lastFocus = "";
    held = false;
    if (!wanted) {
      const r = recents()[0],
        sd = CFG.startDir && CFG.startDir !== "~" && isLocalDrivePath(CFG.startDir) ? CFG.startDir : "";
      wanted = (active && active.cwd && !same(active.cwd, HOME || "") && active.cwd) || (r && r.p) || sd;
    }
    box.classList.add("on");
    document.body.classList.toggle("starting", !tabs.length);
    press(true);
    draw(opts && opts.sessions && tabs.length ? ".sses" : wanted ? ".sag" : "#stPick");
    scan();
  }
  function close(quiet) {
    if (!isOpen()) return;
    box.classList.remove("on");
    document.body.classList.remove("starting");
    press(false);
    box.textContent = "";
    requestAnimationFrame(() => {
      fitAll();
      if (!quiet && active) termFocus();
    });
  }
  const isOpen = () => !!(box && box.classList.contains("on"));
  // Chilli opened with nothing to restore. The page links to the tour, so the tour does not pop up by itself over it.
  function first() {
    if (CFG.startPage === false) return false;
    if (!(CFG.help && CFG.help.tourDone)) setPrefExt("help.tourDone", true);
    open();
    return true;
  }
  // the start page with the install help of one agent open
  function install(a) {
    open();
    if (!AG[a]) return;
    openInstall = a;
    draw();
  }
  window.startPage = { open, close, first, isOpen, install, typeInShell };

  const home = $("#bHome");
  if (home) {
    // pressed again it goes back; with no session there is nothing to go back to
    home.onclick = () => {
      if (!isOpen()) open({ sessions: true });
      else if (tabs.length) close();
    };
  }

  /* ---------- "not installed" card inside a session ---------- */
  function missing(o) {
    const t = byId[o.id],
      g = AG[o.agent];
    if (!t || !g) return;
    t.missing = o.agent;
    let c = t.el.querySelector(".smiss");
    const again = !!c;
    if (c) c.remove();
    c = el("div", "smiss");
    const b = el("div", "sbox");
    c.append(b);
    b.setAttribute("role", "alert");
    b.append(
      el("h1", "", g.name + osT(" is not on this PC yet")),
      el("p", "slead", 'Nothing is broken. Install it once, then press "Try again". Your other sessions keep running.'),
    );
    b.append(installInfo(o.agent, { retry: true, cwd: o.cwd || "" }));
    const acts = el("div", "sacts"),
      re = btn("pill go", "Try again", () => retry(t));
    acts.append(
      re,
      btn("pill", "Plain shell instead", () => {
        const cwd = t.cwd || o.cwd || "";
        newTab("shell", { cwd });
        closeTab(t);
      }),
      btn(
        "pill",
        "Start it anyway",
        () => retry(t, true),
        "For a " + t.missing + osT(" command that your PowerShell profile defines"),
      ),
    );
    b.append(acts);
    c.addEventListener("mousedown", e => e.stopPropagation());
    c.addEventListener("contextmenu", e => e.stopPropagation());
    t.el.append(c);
    if (again)
      toast(g.name + " was still not found. If the installer has finished, wait a moment and try again.", "err");
    if (t === active) setTimeout(() => re.focus(), 0);
    if (!info) scan();
    drawCards();
  }
  function retry(t, force) {
    J(
      Object.assign(
        {},
        t.newMsg || { t: "new", id: t.id, kind: "claude", cwd: t.cwd || "", cmd: "", args: "" },
        { cols: t.term.cols, rows: t.term.rows },
        force ? { force: true } : {},
      ),
    );
  }
  function started(o) {
    const t = byId[o.id];
    if (!t) return;
    if (t.missing) {
      t.missing = "";
      const c = t.el.querySelector(".smiss");
      if (c) c.remove();
      if (t === active) {
        fitTab(t);
        termFocus(t);
      }
      drawCards();
    }
    const m = t.newMsg;
    // a recent folder starts an agent with its usual model, so a local session is not one of them
    if (m && !m.restart && !m.cmd && !m.local && t.name !== "Install")
      remember(o.cwd, m.agent || (m.typed ? "typed" : m.kind), m.typed);
  }

  /* ---------- finish update: the background part is still the previous version ---------- */
  let HI = null;
  function hostInfo(o) {
    HI = o;
    let c = $("#cHost");
    if (!o.differs) {
      if (c) c.remove();
      return;
    }
    if (!c) {
      c = btn("chip", "Finish update", askRestart);
      c.id = "cHost";
      $("#sPlus").after(c);
    }
    c.title = "The background part of Chilli is still version " + o.host + ". Click to see what a restart does.";
  }
  function askRestart() {
    if (!HI) return;
    const live = tabs.filter(t => !t.ended && !t.missing && !t.machine),
      n = live.length,
      names = live.slice(0, 6).map(tabTitle).join(", ") + (n > 6 ? " and " + (n - 6) + " more" : "");
    choose(
      "Finish the update?",
      "This window is version " +
        HI.version +
        ". The part in the background that keeps your sessions running is still version " +
        HI.host +
        ". Everything works, but new features may be missing until it restarts. " +
        (n
          ? "A restart ends " +
            (n > 1 ? "these " + n + " sessions" : "this session") +
            ": " +
            names +
            (n > 1 ? ". They open again in the same folders." : ". It opens again in the same folder.") +
            " Claude Code continues its conversation; anything else that is running stops. You can also wait: it happens by itself after you close all sessions."
          : "No session is running, so nothing is lost."),
      [
        ["Later", null],
        [
          n ? "Restart and end " + n + " session" + (n > 1 ? "s" : "") : "Restart now",
          n ? "danger" : "go",
          () => J({ t: "start", op: "hostRestart" }),
        ],
      ],
    );
  }

  /* ---------- wiring ---------- */
  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "newTab" && o.initial && !tabs.length && first()) return;
    switch (o && o.t) {
      case "startInfo":
        info = o;
        scanning = false;
        if (openInstall && found(openInstall)) {
          toast(NAME(openInstall) + " is installed. You can start it now.", "ok");
          openInstall = "";
        }
        if (isOpen()) {
          const f = document.activeElement;
          draw(f && box.contains(f) ? focusKey(f) : "");
        }
        return;
      case "startFolder":
        if (/^launch/.test(o.go)) break; // asked by Settings > Launchers
        onFolder(o);
        return;
      case "agentMissing":
        missing(o);
        return;
      case "hostInfo":
        hostInfo(o);
        return;
    }
    const r = route0.apply(this, arguments);
    if (o && o.t === "started") started(o);
    return r;
  };
  const act0 = window.activate;
  window.activate = function (t) {
    if (t) close(true);
    const r = act0.apply(this, arguments);
    if (t && t.missing) {
      const b = t.el.querySelector(".smiss .pill.go:last-of-type,.smiss .pill.go");
      if (b) b.focus();
    }
    return r;
  };
  const cards0 = window.drawCards;
  window.drawCards = function () {
    const r = cards0.apply(this, arguments);
    refresh();
    return r;
  };
  // actions that need a session
  const NEED = new Set(["closeTab", "find", "copy", "paste", "richInput", "splitRight", "splitDown"]);
  const run0 = window.run;
  window.run = function (a) {
    if (a === "start") return open();
    if (!active && NEED.has(a)) return toast("Start a session first");
    return run0.apply(this, arguments);
  };
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    if (!active) {
      const no = /^(Rename session|Close session|Find in terminal|Rich input|Attach files to the session|Send )/;
      for (let i = L.length - 1; i >= 0; i--) if (no.test(L[i].label)) L.splice(i, 1);
    }
    L.push({
      label: "Home",
      hint: "open sessions, folder, agent, recent folders",
      fn: () => open({ sessions: true }),
    });
    return L;
  };
  const plus0 = window.plusMenu;
  window.plusMenu = function () {
    const r = plus0.apply(this, arguments);
    const m = $("#menu"),
      d = el("div", "", "Choose folder and agent…");
    d.dataset.icon = "folder";
    d.onclick = () => {
      m.classList.remove("on");
      open();
    };
    m.insertBefore(d, m.firstChild);
    return r;
  };
  addEventListener("focus", () => {
    if (isOpen() && !scanning) scan();
  }); // back from an installer or the browser
  const about0 = window.helpAboutExtra;
  window.helpAboutExtra = function () {
    const w = el("div");
    if (about0) w.append(about0());
    const v = (HI && HI.version) || (info && info.version) || "";
    const p = el(
      "p",
      "note",
      (v ? "Version " + v + ". " : "") +
        (HI && HI.differs ? "The background part is still version " + HI.host + ". " : ""),
    );
    const row = el("div", "sacts");
    row.append(btn("pill", "Updates and versions", () => openSettings("updates")));
    if (HI && HI.differs)
      row.append(
        btn("pill", "Finish update", () => {
          window.closeOverlays();
          askRestart();
        }),
      );
    w.append(p, row);
    return w;
  };
  // a narrow window: the panels lie over the session, so they start closed there and come back when there is room again
  let wasNarrow = NARROW();
  if (wasNarrow) {
    showSide = false;
    showExp = false;
  }
  addEventListener("resize", () => {
    const n = NARROW();
    if (n === wasNarrow) return;
    wasNarrow = n;
    if (n) {
      showSide = false;
      showExp = false;
    } else {
      showSide = store.get("side", null);
      showExp = store.get("exp", null);
    }
    applyLayout();
  });
})();
