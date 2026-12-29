/* Local models: the dialog (folder, model, agent, Start), the card of a session whose model does not answer, and the details
   behind the label. Loaded on first use by local-boot.js. Texts: local-model.js. Window side: app/LocalHost.cs. */
(function () {
  "use strict";
  const M = window.LocalModel;
  const SHOW_LOADING_MS = 200,
    ANSWER_MS = 15000;
  const OLLAMA_MODELS = "https://ollama.com/search?c=tools",
    GET_OLLAMA = "https://ollama.com/download",
    GET_LM_STUDIO = "https://lmstudio.ai/download";

  const el = (tag, cls, text) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text != null) e.textContent = text;
    return e;
  };
  const button = (text, action, cls, title) => {
    const b = el("button", "pill" + (cls ? " " + cls : ""), text);
    b.type = "button";
    b.onclick = action;
    if (title) b.title = title;
    return b;
  };
  const link = (text, url) => button(text, () => window.open(url, "_blank"), "", "Opens in your browser");
  const last = () => {
    const v = store.get("localModel", {});
    return v && typeof v === "object" ? v : {};
  };

  let box = null, // the dialog while it is open
    found = null, // the last answer of the window: servers, agents, installed, memory
    rows = [],
    folder = "",
    chosen = "",
    prefer = "", // the built-in model to choose once the list is there
    agent = "",
    error = null, // { text, anyway }
    step = "", // "", "folder", "check"
    anyway = false,
    request = 0,
    looking = 0,
    waitTimer = 0;
  const answers = new Map(); // request number -> what to do with the answer (details, card)

  const row = () => rows.find(r => r.id === chosen);

  /* ---------- asking the window ---------- */
  function look() {
    looking = ++request;
    error = null;
    J({ t: "local", op: "find", rid: looking, port: +last().port || 0 });
    clearTimeout(waitTimer);
    waitTimer = setTimeout(() => {
      if (!looking) return;
      looking = 0;
      found = found || { servers: [], agents: [], installed: [], memory: 0 };
      draw();
    }, ANSWER_MS);
    setTimeout(() => looking && draw(), SHOW_LOADING_MS);
  }
  function onFound(o) {
    if (o.rid !== looking) return;
    looking = 0;
    found = o;
    rows = M.rows(o.servers, last(), o.memory);
    const usable = rows.filter(r => !r.problem),
      asked = prefer && usable.find(r => r.server === "chilli" && r.name === prefer);
    if (asked) chosen = asked.id;
    prefer = "";
    if (!usable.some(r => r.id === chosen)) chosen = usable.length ? usable[0].id : "";
    if (!o.agents.includes(agent)) agent = M.firstAgent(o.agents, last().agent);
    draw();
  }
  function onReady(o) {
    if (o.rid !== request || step !== "check") return;
    step = "";
    const r = row();
    if (o.problem) {
      error = {
        text: M.problemText(o.problem, {
          server: r.server,
          port: r.port,
          name: r.name,
          agent,
          context: o.context,
        }),
        anyway: o.problem === "context" || o.problem === "unknown",
      };
      return draw(".lmerr button, .lmgo");
    }
    store.set("localModel", { ...last(), agent, model: r.name, server: r.server, folder });
    const started = agent;
    close();
    if (window.startPage) startPage.close(true);
    (window.openNew || newTab)(started === "claude" ? "claude" : "shell", {
      cwd: folder,
      agent: started === "claude" ? "" : started,
      name: started === "claude" ? "" : M.agentName(started),
      local: o.ticket,
    });
  }
  function message(o) {
    const answer = answers.get(o.rid);
    if (answer) {
      answers.delete(o.rid);
      return answer(o);
    }
    if (!box) return;
    if (o.t === "localFound") onFound(o);
    else onReady(o);
  }
  // the answer to "does this folder exist" or "choose a folder"; false = it was not asked here
  function onFolder(o) {
    if (o.go !== "local" && o.go !== "localPick") return false;
    if (!box) return true;
    if (o.cancelled) return true;
    if (!o.ok) {
      step = "";
      error = { text: o.path ? "This folder does not exist: " + o.path : "Choose a folder first." };
      draw("#lmFolder");
      return true;
    }
    folder = o.path;
    if (o.go === "local" && step === "folder") check();
    else draw("#lmFolder");
    return true;
  }

  /* ---------- Start ---------- */
  // Only a real click or key of the user starts a local session, never a script or an agent that presses buttons
  function start(e, force) {
    if (!e.isTrusted || step || !row() || !agent) return;
    anyway = force;
    error = null;
    if (!folder.trim()) {
      J({ t: "start", op: "pick", path: "", go: "localPick" });
      return;
    }
    step = "folder";
    J({ t: "start", op: "folder", path: folder, go: "local" });
    draw();
  }
  function check() {
    const r = row();
    if (!r) {
      step = "";
      return draw();
    }
    step = "check";
    looking = 0; // the window drops a search that is still running
    J({ t: "local", op: "prepare", rid: ++request, server: r.server, port: r.port, model: r.name, agent, anyway });
    draw(".lmcancel");
  }
  function cancel() {
    if (!step) return close();
    step = "";
    request++;
    J({ t: "local", op: "cancel" });
    draw(".lmgo");
  }

  /* ---------- the dialog ---------- */
  function folderPart() {
    const label = el("label", "lml", "Folder");
    label.htmlFor = "lmFolder";
    const line = el("div", "lmline"),
      input = el("input");
    input.id = "lmFolder";
    input.type = "text";
    input.spellcheck = false;
    input.placeholder = "The folder of your project";
    input.value = input.title = folder;
    input.disabled = !!step;
    input.oninput = () => (folder = input.value);
    const pick = button("Choose…", () => J({ t: "start", op: "pick", path: folder, go: "localPick" }));
    pick.disabled = !!step;
    line.append(input, pick);
    return [label, line];
  }

  function modelRow(r) {
    const line = el("label", "lmrow" + (r.problem ? " off" : "")),
      input = el("input"),
      text = el("span", "lmtext"),
      name = el("b", "", r.label);
    input.type = "radio";
    input.name = "lmModel";
    input.value = r.id;
    input.checked = r.id === chosen;
    input.disabled = !!r.problem || !!step;
    input.onchange = () => {
      chosen = r.id;
      error = null;
      draw('input[name="lmModel"]:checked');
    };
    name.title = r.label;
    text.append(name, el("small", "", r.problem || r.facts.join(" · ")));
    line.append(input, text);
    return line;
  }

  function modelPart() {
    const head = el("div", "lmhead"),
      again = button(looking ? "Looking…" : "Check again", look, "lmagain", "Look for model programs again");
    again.disabled = !!looking || !!step;
    const title = el("h3", "lml", "Model");
    title.id = "lmModels";
    const more = button("Models…", openModels, "lmagain", "Download, add and remove built-in models");
    more.disabled = !!step;
    head.append(title, more, again);
    if (!found) return [head, el("p", "lmnote", "Looking for model programs on this computer…")];
    if (!rows.some(r => !r.problem)) return [head, emptyPart(), ...(rows.length ? [modelList()] : []), portPart()];
    return [head, modelList(), portPart()];
  }
  function modelList() {
    const list = el("div", "lmlist");
    list.setAttribute("role", "radiogroup");
    list.setAttribute("aria-labelledby", "lmModels");
    list.append(...rows.map(modelRow));
    return list;
  }

  // many people only want to ask something: no folder and no agent needed
  function talkPart() {
    const line = el("div", "lmline");
    line.append(
      el("span", "lmnote", "Only want to ask something?"),
      button("Chat without an agent", () => {
        close();
        window.localModels.chat({ fresh: true });
      }),
    );
    return line;
  }
  function openModels() {
    close();
    window.localModels.models();
  }
  function emptyPart() {
    const state = M.emptyState(found),
      card = el("div", "lmcard"),
      actions = el("div", "lmacts");
    card.append(el("b", "", state.title), el("p", "", state.text));
    actions.append(button("Get a model…", openModels, "go", "Download a model, or add a file you have"));
    if (state.kind === "none") actions.append(link("Get Ollama", GET_OLLAMA), link("Get LM Studio", GET_LM_STUDIO));
    if (state.kind === "noModel" && state.server === "ollama")
      actions.append(
        link("Models for agents", OLLAMA_MODELS),
        button(
          "Open a shell with this command",
          () => {
            close();
            startPage.typeInShell("ollama pull ", "", "Type the name of the model, then press Enter.");
          },
          "",
          "The command is typed for you. Nothing runs until you press Enter.",
        ),
      );
    if (actions.children.length) card.append(actions);
    return card;
  }

  // llama.cpp and others can use any port
  function portPart() {
    const part = el("details", "lmport"),
      line = el("div", "lmline"),
      input = el("input");
    part.open = !!last().port;
    input.type = "text";
    input.inputMode = "numeric";
    input.maxLength = 5;
    input.id = "lmPort";
    input.value = last().port || "";
    input.setAttribute("aria-label", "Port number");
    const apply = () => {
      const port = +input.value.trim();
      if (input.value.trim() && !(Number.isInteger(port) && port > 0 && port < 65536)) {
        error = { text: "A port is a number from 1 to 65535." };
        return draw("#lmPort");
      }
      store.set("localModel", { ...last(), port: port || 0 });
      look();
    };
    input.onkeydown = e => {
      if (e.key !== "Enter") return;
      e.preventDefault();
      apply();
    };
    line.append(input, button("Look there", apply));
    part.append(
      el("summary", "", "My model program uses another port"),
      el("p", "lmnote", "Chilli looks only on this computer."),
      line,
    );
    return part;
  }

  function agentPart() {
    const list = el("div", "lmlist lmagents");
    list.setAttribute("role", "radiogroup");
    list.setAttribute("aria-labelledby", "lmAgents");
    for (const a of M.AGENTS) {
      const here = found.agents.includes(a.id),
        problem = here ? M.agentProblem(a.id, row()) : "",
        line = el("label", "lmrow" + (here && !problem ? "" : " off")),
        text = el("span", "lmtext"),
        input = el("input");
      input.type = "radio";
      input.name = "lmAgent";
      input.value = a.id;
      input.checked = here && a.id === agent;
      input.disabled = !here || !!step;
      input.onchange = () => {
        agent = a.id;
        error = null;
        draw('input[name="lmAgent"]:checked');
      };
      text.append(el("b", "", a.name), el("small", "", here ? problem || a.note : "Not installed"));
      line.append(input, text);
      if (!here)
        line.append(
          button(
            "How to get it",
            () => {
              close();
              startPage.install(a.id);
            },
            "",
            "Shows the install command of " + a.name,
          ),
        );
      list.append(line);
    }
    const title = el("h3", "lml", "Agent");
    title.id = "lmAgents";
    return [title, list];
  }

  function notesPart() {
    const list = [];
    if (step === "check") {
      const p = el("p", "lmwait", "Checking the model. Loading a big one can take some minutes…");
      p.setAttribute("role", "status");
      list.push(p);
    } else if (error) {
      const p = el("div", "lmerr");
      p.setAttribute("role", "alert");
      p.append(el("span", "", error.text));
      if (error.anyway) p.append(button("Start anyway", e => start(e, true)));
      list.push(p);
    } else
      for (const w of M.warnings(row(), found ? found.memory : 0))
        list.push(el("p", w.level === "bad" ? "lmerr" : "lmwarn", w.text));
    return list;
  }

  function draw(focus) {
    if (!box) return;
    const body = box.querySelector(".lmbody"),
      scroll = body ? body.scrollTop : 0,
      portOpen = !!box.querySelector(".lmport[open]"),
      portText = (box.querySelector("#lmPort") || {}).value,
      before = document.activeElement,
      hadFocus = box.contains(before),
      beforeId = hadFocus && before.id;
    const card = box.firstChild;
    card.textContent = "";

    const head = el("header"),
      title = el("h2", "", "Start with a local model"),
      x = el("button", "ib");
    title.id = "lmTitle";
    x.type = "button";
    x.title = "Close (Esc)";
    x.setAttribute("aria-label", "Close");
    x.innerHTML = svg("close");
    x.onclick = close;
    head.append(title, x);

    const middle = el("div", "lmbody");
    middle.append(
      el("p", "lmnote", "The model runs on this computer. An agent uses it to work in your folder."),
      talkPart(),
      ...folderPart(),
      ...modelPart(),
    );
    if (found && row()) middle.append(...agentPart());

    const foot = el("footer"),
      acts = el("div", "lmacts"),
      go = button(step ? "Starting…" : "Start", e => start(e, false), "go lmgo"),
      stop = button("Cancel", cancel, "lmcancel");
    go.disabled = !!step || !row() || !agent || !!M.agentProblem(agent, row());
    acts.append(stop, go);
    foot.append(
      ...notesPart(),
      el(
        "p",
        "lmnote",
        "The first answer can take a minute or more. The agent may still open web pages and check for updates.",
      ),
      acts,
    );
    card.append(head, middle, foot);

    middle.scrollTop = scroll;
    const port = box.querySelector(".lmport");
    if (port && portOpen) {
      port.open = true;
      if (portText !== undefined && beforeId === "lmPort") box.querySelector("#lmPort").value = portText;
    }
    const wanted =
      (focus && box.querySelector(focus)) ||
      (beforeId && box.querySelector("#" + beforeId)) ||
      (hadFocus && (go.disabled ? stop : go));
    if (wanted) wanted.focus();
  }

  function onKey(e) {
    e.stopPropagation(); // the shortcuts of the window belong to the sessions behind this dialog
    if (e.key === "Escape") {
      e.preventDefault();
      cancel();
    } else if (
      e.key === "Enter" &&
      e.target.type !== "button" &&
      e.target.tagName !== "SUMMARY" &&
      !e.defaultPrevented
    ) {
      e.preventDefault();
      if (!box.querySelector(".lmgo").disabled) start(e, false);
    } else if (e.key === "Tab") {
      const all = [...box.querySelectorAll("button,input,summary")].filter(x => !x.disabled && x.offsetParent),
        end = e.shiftKey ? all[0] : all[all.length - 1];
      if (document.activeElement !== end) return;
      e.preventDefault();
      (e.shiftKey ? all[all.length - 1] : all[0]).focus();
    }
  }

  // wanted: { server, model } chosen on the Models page
  function open(wanted) {
    if (box) return;
    box = el("div");
    box.id = "local";
    const card = el("div", "lmbox");
    card.setAttribute("role", "dialog");
    card.setAttribute("aria-modal", "true");
    card.setAttribute("aria-labelledby", "lmTitle");
    box.append(card);
    box.addEventListener("keydown", onKey);
    box.addEventListener("mousedown", e => {
      e.stopPropagation();
      if (e.target === box && !step) close();
    });
    document.body.append(box);
    const here = active && !active.machine && isLocalDrivePath(active.cwd) && active.cwd !== HOME ? active.cwd : "";
    found = null;
    rows = [];
    error = null;
    step = "";
    folder = here || (isLocalDrivePath(last().folder) ? last().folder : "");
    chosen = "";
    prefer = wanted && wanted.server === "chilli" ? String(wanted.model) : "";
    agent = "";
    draw("#lmFolder");
    look();
  }
  function close() {
    if (!box) return;
    if (step || looking) J({ t: "local", op: "cancel" });
    clearTimeout(waitTimer);
    looking = 0;
    step = "";
    request++;
    box.remove();
    box = null;
    if (active && !(window.startPage && startPage.isOpen())) termFocus();
  }

  /* ---------- a session whose model does not answer: nothing is started ---------- */
  function down(t, problem) {
    const old = t.el.querySelector(".smiss");
    if (old) old.remove();
    t.missing = "local";
    const info = t.local || {},
      known = !!info.model;
    const card = el("div", "smiss"),
      inner = el("div", "sbox"),
      acts = el("div", "sacts");
    inner.setAttribute("role", "alert");
    inner.append(
      el("h1", "", known ? "The local model is not ready" : "This local session cannot start"),
      el("p", "", M.problemText(problem, info)),
      el(
        "p",
        "slead",
        (known ? "This session used " + info.model + " in " + M.serverName(info.server) + ". " : "") +
          "Nothing was started, and nothing was sent to a cloud model.",
      ),
    );
    if (known && problem !== "lost") {
      const again = button("Check again", () => {
        again.disabled = true;
        again.textContent = "Checking…";
        restart(t);
      });
      again.classList.add("go");
      acts.append(again);
    } else acts.append(button("Start with a local model…", open, "go"));
    acts.append(button("Close session", () => closeTab(t)));
    inner.append(acts);
    card.append(inner);
    card.addEventListener("mousedown", e => e.stopPropagation());
    card.addEventListener("contextmenu", e => e.stopPropagation());
    t.el.append(card);
    if (t === active && !box) setTimeout(() => acts.firstChild.focus(), 0);
    drawCards();
  }
  // the same start again; the window takes model and agent from its own record
  function restart(t) {
    const first = t.newMsg || { t: "new", id: t.id, kind: t.kind, cwd: t.cwd || "", cmd: "", args: "", restart: true };
    J({ ...first, cols: t.term.cols, rows: t.term.rows, local: true });
  }

  /* ---------- details behind the label ---------- */
  function details(t) {
    const info = t.local || {};
    const rid = ++request;
    let shown = false;
    const show = answer => {
      if (shown || !tabs.includes(t)) return;
      shown = true;
      const server = answer && (answer.servers || []).find(s => s.port === info.port && s.kind === info.server);
      if (t.local) t.local.silent = !!info.model && !server;
      drawStatus();
      choose(
        "Local model",
        M.details(info) +
          (!info.model
            ? ""
            : server
              ? " " + M.serverName(info.server) + " answers now."
              : " " + M.serverName(info.server) + " does not answer now. Open it, then go on in this session."),
        [["Close", null]],
      );
    };
    answers.set(rid, show);
    J({ t: "local", op: "find", rid, port: info.port || 0 });
    setTimeout(() => {
      answers.delete(rid);
      show(null);
    }, ANSWER_MS);
  }

  window.LocalUI = { open, down, details, message, folder: onFolder };
})();
