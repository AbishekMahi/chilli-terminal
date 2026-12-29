/* Built-in local models: the Models dialog and the switch menu of the status bar. Loaded on first use by local-boot.js. Texts and
   rules: models-core.js. Window side: messages with t "models". Lists are updated in place, because the window sends a new list
   several times a second while something loads: a redraw would take the button away from under the pointer and the keyboard. */
(function () {
  "use strict";
  const C = window.ModelsCore;
  const ANSWER_MS = 30000,
    TYPE_MS = 400, // a pause in typing
    TOLD = "modelsSwitchTold";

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
  const send = (op, more) => J({ t: "models", op, ...more });
  // only a real click or key of the user may change the library or the running model, never a script or an agent
  const trusted = e => !!e && e.isTrusted;
  const set = (node, text) => {
    if (node.textContent !== text) node.textContent = text;
  };

  let data = null, // the last modelsList
    box = null, // the dialog while it is open
    tab = "mine",
    words = "",
    search = null, // { rid, words, loading, problem, repos }
    openRepo = "",
    files = null, // { rid, repo, loading, problem, files, skipped }
    request = 0,
    waitTimer = 0,
    typeTimer = 0,
    added = "", // the id of the model just added
    said = null, // { text, bad } in the foot of the dialog
    switching = "", // the id of the model asked for
    outcome = null, // the answer to the last switch, while the menu is open
    pop = null; // the switch menu: { node, anchor, anchorId, confirm }
  const starting = new Set(); // downloads asked for, not yet in the list

  const models = () => (data && data.models) || [];
  const jobs = () => (data && data.jobs) || [];
  const engine = () => (data && data.engine) || null;

  /* ---------- keep a list in step without building it again ---------- */
  // items by key; a node is built again only when its signature changes, else only update() runs
  function sync(parent, items, keyOf, signOf, build, update) {
    const old = new Map([...parent.children].map(n => [n.mdKey, n]));
    let at = parent.firstChild;
    for (const item of items) {
      const key = keyOf(item),
        sign = signOf(item);
      let node = old.get(key);
      old.delete(key);
      if (!node || node.mdSign !== sign) {
        const fresh = build(item);
        fresh.mdKey = key;
        fresh.mdSign = sign;
        if (node) {
          const focused = node.contains(document.activeElement) && document.activeElement.dataset.act;
          if (at === node) at = fresh;
          node.replaceWith(fresh);
          if (focused !== false) {
            const to = fresh.querySelector('[data-act="' + focused + '"]') || fresh.querySelector("button");
            if (to) to.focus();
          }
        }
        node = fresh;
      }
      if (update) update(node, item);
      if (node === at) at = at.nextSibling;
      else parent.insertBefore(node, at);
    }
    for (const n of old.values()) n.remove();
  }
  const act = (b, name) => ((b.dataset.act = name), b);

  function bar() {
    const b = el("div", "mdbar");
    b.setAttribute("role", "progressbar");
    b.setAttribute("aria-valuemin", "0");
    b.setAttribute("aria-valuemax", "100");
    b.append(el("i"));
    return b;
  }
  function setBar(b, p, name) {
    b.hidden = p === null;
    if (p === null) return;
    b.setAttribute("aria-valuenow", p);
    b.setAttribute("aria-label", name);
    b.firstChild.style.width = p + "%";
  }
  const fitTag = level => {
    const f = C.fitInfo(level);
    return el("span", "mdfit " + f.cls, f.text);
  };

  /* ---------- the engine ---------- */
  function drawEngine() {
    const part = box.querySelector(".mdengine"),
      note = C.engineNote(engine(), models()),
      sign = note ? engine().state + "|" + (note.action || "") : "";
    if (part.mdSign !== sign) {
      part.mdSign = sign;
      part.textContent = "";
      if (note) {
        const card = el("div", "mdnotice" + (note.bad ? " bad" : "")),
          line = el("div", "mdline"),
          text = el("span", "mdgrow");
        card.setAttribute("role", note.bad ? "alert" : "status");
        line.append(text);
        if (note.action) line.append(button(note.action, e => trusted(e) && send("engine")));
        card.append(line, bar());
        part.append(card);
      }
    }
    if (!note) return;
    set(part.querySelector(".mdgrow"), note.text);
    setBar(part.querySelector(".mdbar"), note.percent, "Progress");
  }

  /* ---------- downloads ---------- */
  function jobRow(j) {
    const row = el("li", "mdrow mdjob"),
      top = el("div", "mdline"),
      name = el("b", "mdgrow mdname", C.leaf(j.file)),
      acts = el("div", "mdacts");
    name.title = C.clean(j.repo + " / " + j.file, 400);
    const item = () => jobs().find(x => x.job === j.job) || j;
    const control = (text, op, label) => {
      const b = act(
        button(text, e => trusted(e) && send(op, { job: j.job })),
        op,
      );
      b.setAttribute("aria-label", label + " " + C.leaf(j.file));
      return b;
    };
    if (j.state === "running") acts.append(control("Pause", "pause", "Pause"));
    if (j.state === "paused") acts.append(control("Resume", "resume", "Resume"));
    if (j.state === "failed") acts.append(control("Try again", "resume", "Try again"));
    const stop = act(
      button("Cancel", e => askCancel(e, item())),
      "cancel",
    );
    stop.setAttribute("aria-label", "Cancel the download of " + C.leaf(j.file));
    acts.append(stop);
    top.append(name, acts);
    row.append(top, el("small", j.state === "failed" ? "mdbad" : ""), bar());
    return row;
  }
  function drawJobs() {
    const part = box.querySelector(".mdjobs");
    part.hidden = !jobs().length;
    sync(
      part.querySelector("ul"),
      jobs().slice(0, 50),
      j => String(j.job),
      j => j.state + "|" + (j.problem || ""),
      jobRow,
      (row, j) => {
        set(row.querySelector("small"), C.jobText(j));
        setBar(
          row.querySelector(".mdbar"),
          j.state === "failed" ? null : C.percent(j.done, j.size),
          "Download of " + C.leaf(j.file),
        );
      },
    );
  }
  function askCancel(e, j) {
    if (!trusted(e)) return;
    const stop = () => {
      send("cancel", { job: j.job });
      refocus();
    };
    if (!(j.done > 0)) return stop();
    choose(
      "Cancel this download?",
      "The " + C.sizeText(j.done) + " of " + C.leaf(j.file) + " downloaded so far is deleted.",
      [
        ["Keep it", "", refocus],
        [
          "Cancel download",
          "danger",
          () => {
            if (trusted(window.event)) stop();
          },
        ],
      ],
      true,
    );
  }

  /* ---------- on this computer ---------- */
  function startWith(e, id) {
    if (!trusted(e)) return;
    close(true);
    window.localModels.open({ server: "chilli", model: id });
  }
  function chatWith(e, id) {
    if (!trusted(e)) return;
    close(true);
    window.localModels.chat({ model: id, fresh: true });
  }
  function askRemove(e, m) {
    if (!trusted(e)) return;
    const parts = [],
      mine = m.owned && !m.missing;
    const wipe = el("input"),
      label = el("label", "cfn");
    wipe.type = "checkbox";
    wipe.checked = true;
    label.append(wipe, el("span", "", "Also delete the downloaded file (frees " + C.sizeText(m.size) + ")"));
    parts.push(
      el(
        "p",
        "mdwrap",
        C.nameOf(m) +
          (mine
            ? " leaves the list. Chilli downloaded this file."
            : " leaves the list. Chilli does not delete the file."),
      ),
    );
    if (C.inUse(engine(), m.id))
      parts.push(el("p", "", "It is in use: sessions with the built-in model get no answer until you choose another."));
    if (mine) parts.push(label);
    showDialog(
      "Remove this model?",
      parts,
      [
        ["Cancel", ""],
        ["Remove model", "danger"],
      ],
      0,
      i => {
        if (i && trusted(window.event)) send("remove", { id: m.id, deleteFile: mine && wipe.checked });
        refocus();
      },
    );
  }
  function libraryRow(m) {
    const row = el("li", "mdrow" + (m.id === added ? " new" : "")),
      top = el("div", "mdline"),
      name = el("b", "mdgrow mdname", C.nameOf(m)),
      info = el("div", "mdfacts"),
      acts = el("div", "mdacts"),
      problem = C.modelProblem(m);
    name.title = C.clean(m.label, 400);
    top.append(name);
    if (C.inUse(engine(), m.id)) top.append(el("span", "mduse", C.useText(engine())));
    if (!m.missing) info.append(fitTag(m.fit));
    info.append(el("small", "", C.facts(m).join(" · ")));
    if (!problem) {
      const go = act(
        button("Start…", e => startWith(e, m.id), "", "Start a session with this model"),
        "start",
      );
      go.setAttribute("aria-label", "Start a session with " + C.nameOf(m));
      const talk = act(
        button("Chat", e => chatWith(e, m.id), "", "Talk to this model, without an agent"),
        "chat",
      );
      talk.setAttribute("aria-label", "Chat with " + C.nameOf(m));
      acts.append(go, talk);
    }
    const drop = act(
      button("Remove…", e => askRemove(e, m), "mdquiet"),
      "remove",
    );
    drop.setAttribute("aria-label", "Remove " + C.nameOf(m));
    acts.append(drop);
    row.append(top, info);
    if (problem) row.append(el("small", "mdbad", problem));
    row.append(acts);
    return row;
  }
  function drawLibrary() {
    const part = box.querySelector("#mdMine"),
      list = C.libraryRows(models(), engine()),
      state = !data ? "loading" : list.length ? "list" : "empty";
    if (part.mdSign !== state) {
      part.mdSign = state;
      part.textContent = "";
      if (state === "loading") {
        const p = el("p", "mdnote mdlater", "Loading…");
        p.setAttribute("role", "status");
        part.append(p);
      } else if (state === "empty") {
        const card = el("div", "mdempty"),
          acts = el("div", "mdacts");
        acts.append(
          button(
            "Find a model",
            () => {
              showTab("find");
              box.querySelector("#mdWords").focus();
            },
            "go",
          ),
        );
        card.append(
          el("b", "", "No models yet"),
          el("p", "", "Find one to download, or add the models (.gguf files) that you already have."),
          acts,
        );
        part.append(card);
      } else part.append(el("ul", "mdlist"), el("p", "mdnote mdmemory"));
    }
    if (state !== "list") return;
    sync(
      part.querySelector("ul"),
      list,
      m => m.id,
      m => JSON.stringify([m, C.inUse(engine(), m.id) && C.useText(engine())]),
      libraryRow,
    );
    set(
      part.querySelector(".mdmemory"),
      data.memory > 0 ? "This computer has " + C.memoryText(data.memory) + " of memory." : "",
    );
  }

  // The usual folders are looked at by themselves; the whole computer only when the user wants it
  function drawLook() {
    const row = box.querySelector(".mdlook"),
      l = (data && data.look) || {},
      n = +l.found || 0,
      models = n === 1 ? "1 model" : n + " models",
      b = row.querySelector("button");
    row.hidden = tab !== "mine" || !data;
    set(
      row.querySelector("p"),
      l.on
        ? "Searching… " + (+l.folders || 0).toLocaleString("en-US") + " folders, " + models + " found."
        : l.end === "done"
          ? "Search finished: " + models + " found."
          : l.end === "stopped"
            ? "Search stopped: " + models + " found."
            : "A model is missing? Chilli can look in every folder. This can take a minute.",
    );
    set(b, l.on ? "Stop" : "Search this computer");
  }

  /* ---------- find a model ---------- */
  function wait() {
    clearTimeout(waitTimer);
    waitTimer = setTimeout(() => {
      if (search && search.loading) Object.assign(search, { loading: false, problem: "net" });
      if (files && files.loading) Object.assign(files, { loading: false, problem: "net" });
      drawFind();
    }, ANSWER_MS);
  }
  // while typing: after a short pause, from two letters on, and a link only when it is whole
  function typed() {
    clearTimeout(typeTimer);
    const w = C.searchWords(words);
    if (!w) {
      search = null;
      return drawFind();
    }
    if (w.length < 2 || (/^https?:/i.test(w) && !C.isLink(w)) || (search && search.words === w && !search.problem))
      return;
    typeTimer = setTimeout(lookFor, TYPE_MS);
  }
  function lookFor() {
    clearTimeout(typeTimer);
    const w = C.searchWords(words);
    if (!w) return;
    search = { rid: ++request, words: w, loading: true, problem: "", repos: [], sizes: new Map(), asked: new Set() };
    openRepo = "";
    files = null;
    send("search", { rid: search.rid, words: w });
    wait();
    drawFind();
  }
  function showRepo(repo) {
    openRepo = openRepo === repo ? "" : repo;
    files = null;
    if (openRepo) {
      files = { rid: ++request, repo, loading: true, problem: "", files: [], skipped: 0 };
      send("files", { rid: files.rid, repo });
      wait();
    }
    drawFind();
  }
  function download(e, repo, file) {
    if (!trusted(e) || starting.has(repo + "\n" + file) || C.jobFor(jobs(), repo, file)) return;
    starting.add(repo + "\n" + file);
    send("download", { repo, file });
    drawFind();
  }
  function fileRow(repo, f) {
    const row = el("li", "mdfile"),
      text = el("div", "mdgrow"),
      top = el("div", "mdfacts"),
      name = el("small", "mdname", C.leaf(f.file)),
      job = C.jobFor(jobs(), repo, f.file);
    name.title = C.clean(f.file, 400);
    top.append(el("b", "", C.clean(f.quant, 24) || "GGUF"), el("span", "", C.sizeText(f.size)), fitTag(f.fit));
    if (f.suggested) top.append(el("span", "mdbest", "Suggested"));
    text.append(top, name);
    const waiting = starting.has(repo + "\n" + f.file);
    const b = act(
      button(
        job ? "Downloading" : waiting ? "Starting…" : "Download",
        e => download(e, repo, f.file),
        f.suggested ? "go" : "",
      ),
      "get",
    );
    // not "disabled": the keyboard would drop off the button the moment it is used
    b.setAttribute("aria-disabled", !!job || waiting);
    b.setAttribute("aria-label", b.textContent + " " + C.leaf(f.file) + ", " + C.sizeText(f.size));
    row.append(text, b);
    return row;
  }
  function filesPart(part, repo) {
    const state = !files || files.loading ? "loading" : files.problem ? "problem" : "list";
    if (part.mdState !== state) {
      part.mdState = state;
      part.textContent = "";
      if (state === "loading") part.append(el("p", "mdnote mdlater", "Loading the files…"));
      else if (state === "problem") {
        const p = el("p", "mdnote mdbad", C.problemText(files.problem));
        p.setAttribute("role", "alert");
        part.append(p);
      } else part.append(el("ul", "mdfiles"), el("p", "mdnote"));
    }
    if (state !== "list") return;
    const list = C.fileRows(files.files);
    sync(
      part.querySelector("ul"),
      list,
      f => f.file,
      f => JSON.stringify([f, !!C.jobFor(jobs(), repo, f.file), starting.has(repo + "\n" + f.file)]),
      f => fileRow(repo, f),
    );
    set(
      part.querySelector("p"),
      (list.length ? "" : "No file here can be used. Choose another model. ") + C.skippedText(files.skipped),
    );
  }
  // the size is looked up for the rows on screen only, once each
  let seen = null;
  const watchRow = row => {
    if (!seen)
      seen = new IntersectionObserver(
        list => {
          for (const x of list) {
            const repo = x.target.mdKey;
            if (!x.isIntersecting || !search || !repo) continue;
            seen.unobserve(x.target);
            if (search.asked.has(repo)) continue;
            search.asked.add(repo);
            send("size", { rid: search.rid, repo });
          }
        },
        { root: box.querySelector(".mdbody"), rootMargin: "200px" },
      );
    seen.observe(row);
  };
  function drawSize(row, r) {
    const s = C.repoSize(search.sizes.get(r.repo)),
      line = row.querySelector(".mdsize"),
      sign = s.text + "|" + s.fit;
    if (line.mdSign === sign) return;
    line.mdSign = sign;
    line.textContent = "";
    if (s.text) line.append(el("span", "", s.text));
    if (s.fit) line.append(fitTag(s.fit));
  }
  function repoRow(r) {
    const row = el("li", "mdrow"),
      head = el("button", "mdrepo"),
      text = el("span", "mdgrow"),
      full = C.clean(r.repo, 200),
      mark = el("span", "mdmark");
    head.type = "button";
    head.dataset.act = "repo";
    head.title = full;
    head.onclick = () => showRepo(r.repo);
    mark.setAttribute("aria-hidden", "true");
    mark.innerHTML = svg("right");
    text.append(el("b", "mdname", full), el("small", "", C.repoFacts(r).join(" · ")), el("span", "mdfacts mdsize"));
    head.append(mark, text);
    row.append(head, el("div", "mdopen"));
    if (!search.asked.has(r.repo)) watchRow(row);
    return row;
  }
  function drawFind() {
    if (!box) return;
    const part = box.querySelector(".mdresults"),
      state = !search
        ? "start"
        : search.loading
          ? "loading"
          : search.problem
            ? "problem"
            : search.repos.length
              ? "list"
              : "none";
    const sign = state + (search ? "|" + search.rid : "");
    // the list before stays, paler, until the next one is here
    const old = state === "loading" && part.firstChild && part.firstChild.tagName === "UL";
    part.classList.toggle("mdold", !!old);
    part.inert = !!old;
    part.setAttribute("aria-busy", String(state === "loading"));
    if (old) return;
    if (part.mdSign !== sign) {
      part.mdSign = sign;
      part.textContent = "";
      if (state === "list") part.append(el("ul", "mdlist"));
      else {
        const text = {
          start: "Results appear while you type. Try qwen coder, or paste a link to a model on huggingface.co.",
          loading: "Searching…",
          none: "Nothing found. Try fewer or other words, for example qwen or llama.",
        }[state];
        const p = el(
          "p",
          "mdnote" + (state === "problem" ? " mdbad" : state === "loading" ? " mdlater" : ""),
          state === "problem" ? C.problemText(search.problem) : text,
        );
        p.setAttribute("role", state === "problem" ? "alert" : "status");
        part.append(p);
      }
    }
    if (state !== "list") return;
    sync(
      part.querySelector("ul"),
      search.repos.slice(0, 50),
      r => r.repo,
      r => JSON.stringify(r),
      repoRow,
      (row, r) => {
        const on = r.repo === openRepo,
          head = row.firstChild,
          inner = row.lastChild;
        drawSize(row, r);
        head.setAttribute("aria-expanded", on);
        inner.hidden = !on;
        if (on) filesPart(inner, r.repo);
        else if (inner.firstChild) {
          inner.textContent = "";
          inner.mdState = "";
        }
      },
    );
  }

  /* ---------- the dialog ---------- */
  function showTab(name, focus) {
    tab = name;
    for (const b of box.querySelectorAll('[role="tab"]')) {
      const on = b.dataset.tab === tab;
      b.setAttribute("aria-selected", on);
      b.tabIndex = on ? 0 : -1;
      if (on && focus) b.focus();
      box.querySelector("#" + b.getAttribute("aria-controls")).hidden = !on;
    }
    box.querySelector(".mdbody").scrollTop = 0;
    drawLook();
  }
  function drawSaid() {
    const p = box.querySelector(".mdsaid"),
      text = said ? said.text : "";
    p.className = "mdsaid" + (said && said.bad ? " mdbad" : "");
    set(p, text);
  }
  function draw() {
    if (!box) return;
    const had = box.contains(document.activeElement);
    set(box.querySelector("#mdTabMine"), "On this computer" + (models().length ? " (" + models().length + ")" : ""));
    drawEngine();
    drawJobs();
    drawLibrary();
    drawLook();
    drawFind();
    drawSaid();
    if (had && !box.contains(document.activeElement)) refocus();
  }
  function refocus() {
    if (!box || box.contains(document.activeElement) || document.querySelector("#cfm")) return;
    box.querySelector('[role="tab"][aria-selected="true"]').focus();
  }

  function build() {
    const card = el("div", "mdbox");
    card.setAttribute("role", "dialog");
    card.tabIndex = -1; // a click on plain text keeps the keyboard, so Esc still works
    card.setAttribute("aria-modal", "true");
    card.setAttribute("aria-labelledby", "mdTitle");

    const head = el("header"),
      titles = el("div", "mdgrow"),
      title = el("h2", "", "Models"),
      x = el("button", "ib");
    title.id = "mdTitle";
    titles.append(title, el("p", "mdnote", "AI models that run on this computer."));
    x.type = "button";
    x.title = "Close (Esc)";
    x.setAttribute("aria-label", "Close");
    x.innerHTML = svg("close");
    x.onclick = () => close();
    head.append(titles, x);

    const tabsRow = el("div", "mdtabs");
    tabsRow.setAttribute("role", "tablist");
    const panels = [
      ["mine", "mdTabMine", "mdMine", "On this computer"],
      ["find", "mdTabFind", "mdFind", "Find a model"],
    ].map(([name, id, panel, text]) => {
      const b = el("button", "", text);
      b.type = "button";
      b.id = id;
      b.dataset.tab = name;
      b.setAttribute("role", "tab");
      b.setAttribute("aria-controls", panel);
      b.onclick = () => showTab(name);
      tabsRow.append(b);
      const p = el("div");
      p.id = panel;
      p.setAttribute("role", "tabpanel");
      p.setAttribute("aria-labelledby", id);
      return p;
    });

    const downloads = el("section", "mdjobs"),
      dl = el("ul", "mdlist");
    dl.setAttribute("aria-label", "Downloads");
    downloads.append(el("h3", "", "Downloads"), dl);

    const form = el("form", "mdline"),
      input = el("input"),
      go = el("button", "pill", "Search");
    input.id = "mdWords";
    input.type = "text";
    input.spellcheck = false;
    input.maxLength = 500;
    input.placeholder = "Name or link of a model";
    input.setAttribute("aria-label", "Name or link of a model");
    input.value = words;
    input.oninput = () => {
      words = input.value;
      typed();
    };
    go.type = "submit";
    form.onsubmit = e => {
      e.preventDefault();
      lookFor();
    };
    form.append(input, go);
    panels[1].append(
      form,
      el("p", "mdnote mdsmall", "Searching and downloading use huggingface.co."),
      el("div", "mdresults"),
    );

    const middle = el("div", "mdbody");
    const look = el("div", "mdlook");
    look.append(
      el("p", "mdnote"),
      button("Search this computer", e => {
        if (trusted(e)) send(data && data.look && data.look.on ? "lookStop" : "look");
      }),
    );
    middle.append(el("div", "mdengine"), downloads, ...panels, look);

    const foot = el("footer"),
      status = el("p", "mdsaid"),
      add = button("Add a file…", e => {
        if (!trusted(e)) return;
        said = null;
        drawSaid();
        send("add");
      }),
      addFolder = button("Add a folder…", e => {
        if (trusted(e)) send("addFolder");
      });
    status.setAttribute("role", "status");
    foot.append(status, addFolder, add);
    card.append(head, tabsRow, middle, foot);
    return card;
  }

  function onKey(e) {
    e.stopPropagation(); // the shortcuts of the window belong to the sessions behind this dialog
    const at = e.target;
    if (e.key === "Escape") {
      e.preventDefault();
      close();
    } else if (at.getAttribute("role") === "tab" && /^(ArrowLeft|ArrowRight|Home|End)$/.test(e.key)) {
      e.preventDefault();
      showTab(e.key === "Home" ? "mine" : e.key === "End" ? "find" : tab === "mine" ? "find" : "mine", true);
    } else if (e.key === "Tab") {
      const all = [...box.querySelectorAll("button,input")].filter(
          b => !b.disabled && b.tabIndex >= 0 && b.offsetParent,
        ),
        end = e.shiftKey ? all[0] : all[all.length - 1];
      if (document.activeElement !== end && document.activeElement !== box.firstChild) return;
      e.preventDefault();
      (e.shiftKey ? all[all.length - 1] : all[0]).focus();
    }
  }

  // options: { tab: "mine" | "find" }
  function open(options) {
    closeMenu();
    const wanted = options && (options.tab === "find" || options.tab === "mine") ? options.tab : "";
    if (box) {
      if (wanted) showTab(wanted, true);
      return;
    }
    box = el("div");
    box.id = "models";
    box.append(build());
    box.addEventListener("keydown", onKey);
    box.addEventListener("mousedown", e => {
      e.stopPropagation();
      if (e.target === box) close();
    });
    document.body.append(box);
    said = null;
    added = "";
    send("list");
    showTab(wanted || "mine");
    draw();
    box.querySelector(wanted === "find" ? "#mdWords" : '[role="tab"][aria-selected="true"]').focus();
  }
  // quiet: something else takes the keyboard next
  function close(quiet) {
    if (!box) return;
    clearTimeout(typeTimer);
    clearTimeout(waitTimer);
    // a search without an answer is asked again next time
    if (search && search.loading) search = null;
    if (files && files.loading) {
      files = null;
      openRepo = "";
    }
    starting.clear();
    if (seen) seen.disconnect();
    seen = null;
    box.remove();
    box = null;
    if (quiet !== true && active && !(window.startPage && startPage.isOpen())) termFocus();
  }

  /* ---------- the switch menu of the status bar ---------- */
  function closeMenu(back) {
    if (!pop) return;
    const { node, anchor, anchorId } = pop;
    pop = null;
    outcome = null;
    document.removeEventListener("mousedown", outside, true);
    removeEventListener("resize", leave);
    removeEventListener("blur", leave);
    node.remove();
    if (!back) return;
    const to = anchor && anchor.isConnected ? anchor : anchorId && document.getElementById(anchorId);
    if (to) to.focus();
    else if (active) termFocus();
  }
  const leave = () => closeMenu();
  function outside(e) {
    const a = pop.anchor,
      onAnchor = (a && a.contains(e.target)) || (pop.anchorId && e.target.closest("#" + pop.anchorId));
    if (!pop.node.contains(e.target) && !onAnchor) closeMenu();
  }
  function use(e, id) {
    if (!trusted(e) || switching) return;
    if (pop.extra) pop.extra.local();
    store.set(TOLD, true);
    switching = id;
    outcome = null;
    pop.confirm = "";
    send("use", { id });
    drawMenu();
  }
  function choice(e, m) {
    if (!trusted(e) || switching || !C.usable(m)) return;
    if (C.inUse(engine(), m.id)) {
      if (pop.extra) pop.extra.local();
      return closeMenu(true);
    }
    if (store.get(TOLD, false)) return use(e, m.id);
    pop.confirm = m.id;
    drawMenu();
  }
  function menuItem(m) {
    const b = el("button", "mdmi"),
      on = C.inUse(engine(), m.id) && !(pop.extra && pop.extra.items.some(x => x.on)),
      note = m.missing ? "File not found" : m.tools === false ? "No tools" : C.fitInfo(m.fit).text,
      text = el("span", "mdgrow");
    b.type = "button";
    b.setAttribute("role", "menuitemradio");
    b.setAttribute("aria-checked", on);
    b.tabIndex = -1;
    b.title = C.clean(m.label, 400);
    if (!C.usable(m) || (switching && switching !== m.id)) b.setAttribute("aria-disabled", "true");
    text.append(el("span", "mdname", C.nameOf(m)), el("small", "", note));
    const check = el("span", "mdcheck", on ? "✓" : "");
    check.setAttribute("aria-hidden", "true");
    b.append(check, text);
    b.onclick = e => choice(e, m);
    b.dataset.id = m.id;
    return b;
  }
  // the models of the user's own services, in the chat only
  function extraItem(x, i) {
    const b = el("button", "mdmi"),
      text = el("span", "mdgrow"),
      check = el("span", "mdcheck", x.on ? "✓" : "");
    b.type = "button";
    b.setAttribute("role", "menuitemradio");
    b.setAttribute("aria-checked", !!x.on);
    b.tabIndex = -1;
    b.dataset.id = "extra" + i;
    text.append(el("span", "mdname", C.clean(x.name, 200)), el("small", "", C.clean(x.note, 200)));
    check.setAttribute("aria-hidden", "true");
    b.append(check, text);
    b.onclick = e => {
      if (!trusted(e) || !pop) return;
      closeMenu(true);
      x.pick();
    };
    return b;
  }
  function drawMenu() {
    if (!pop) return;
    const node = pop.node,
      list = C.libraryRows(models(), engine()).sort((a, b) => C.nameOf(a).localeCompare(C.nameOf(b))),
      e = engine(),
      busy = switching || (e && e.state === "loading" ? e.model : ""),
      percent = e && e.state === "loading" && e.percent > 0 ? Math.min(100, Math.floor(e.percent)) : null,
      confirm = list.find(m => m.id === pop.confirm);
    // the percentage is set in place, so the list is only built again when something else changes
    const sign = JSON.stringify([
      !data,
      confirm && confirm.id,
      !!busy,
      outcome,
      list.map(m => [m.id, m.label, m.fit, m.missing, m.tools, C.inUse(e, m.id)]),
      switching,
    ]);
    if (node.mdSign !== sign) {
      node.mdSign = sign;
      const focused = node.contains(document.activeElement) ? document.activeElement.dataset.id : null;
      node.textContent = "";
      if (confirm) {
        const ask = el("div", "mdask"),
          acts = el("div", "mdacts"),
          title = el("b", "mdname", "Switch to " + C.nameOf(confirm) + "?"),
          yes = button("Switch model", ev => use(ev, confirm.id), "go");
        title.id = "mdAsk";
        ask.setAttribute("role", "group");
        ask.setAttribute("aria-labelledby", "mdAsk");
        yes.dataset.id = "yes";
        acts.append(
          button("Cancel", () => {
            pop.confirm = "";
            drawMenu();
          }),
          yes,
        );
        ask.append(title, el("p", "", C.SWITCH_WARNING), acts);
        node.append(ask);
      } else {
        const items = el("div", "mditems");
        items.setAttribute("role", "menu");
        items.setAttribute("aria-label", "Built-in model");
        if (!data) items.append(el("p", "mdnote mdlater", "Loading…"));
        else if (!list.length) items.append(el("p", "mdnote", "No models yet. Choose Models… to get one."));
        items.append(...list.map(menuItem));
        if (pop.extra) {
          items.append(...pop.extra.items.map(extraItem));
          const add = el("button", "mdmi mdmore", "Add your own service…");
          add.type = "button";
          add.tabIndex = -1;
          add.setAttribute("role", "menuitem");
          add.dataset.id = "add";
          add.onclick = e => {
            if (!trusted(e)) return;
            const go = pop.extra.add;
            closeMenu();
            go();
          };
          items.append(add);
        }
        const more = el("button", "mdmi mdmore", "Models…");
        more.type = "button";
        more.tabIndex = -1;
        more.setAttribute("role", "menuitem");
        more.dataset.id = "more";
        more.onclick = () => open();
        items.append(more);
        if (busy || outcome) {
          const status = el("div", "mdstatus" + (!busy && outcome.bad ? " mdbad" : ""));
          status.setAttribute("role", !busy && outcome.bad ? "alert" : "status");
          status.append(el("span", "", busy ? "" : outcome.text));
          if (busy) status.append(bar());
          node.append(status);
        }
        node.append(items);
      }
      const all = [...node.querySelectorAll("button")],
        to =
          all.find(b => b.dataset.id === focused) ||
          node.querySelector(".mdask .go") ||
          node.querySelector('[aria-checked="true"]') ||
          all[0];
      if (to) to.focus();
    }
    const status = node.querySelector(".mdstatus");
    if (status && busy) {
      set(
        status.firstChild,
        "Loading " + C.labelOf(models(), busy) + "…" + (percent === null ? "" : " " + percent + "%"),
      );
      setBar(status.querySelector(".mdbar"), percent, "Loading the model");
    }
  }
  function menuKey(e) {
    e.stopPropagation();
    if (e.key === "Escape") {
      e.preventDefault();
      return closeMenu(true);
    }
    const all = [...pop.node.querySelectorAll("button")],
      i = all.indexOf(document.activeElement),
      asking = !!pop.node.querySelector(".mdask");
    if (e.key === "Tab") {
      if (!asking) return closeMenu(true);
      e.preventDefault();
      return all[(i + 1) % all.length].focus();
    }
    let n = -1;
    if (e.key === "ArrowDown") n = (i + 1) % all.length;
    else if (e.key === "ArrowUp") n = i <= 0 ? all.length - 1 : i - 1;
    else if (e.key === "Home") n = 0;
    else if (e.key === "End") n = all.length - 1;
    else return;
    e.preventDefault();
    all[n].focus();
  }
  // anchor: the button of the status bar the menu belongs to; a second use closes it. extra, from the chat: { items: [{ name, note,
  // on, pick }], add, local } = the services beside the built-in models; local is called when one of those is chosen
  function menu(anchor, extra) {
    if (pop) return closeMenu(true);
    const node = el("div");
    node.id = "mdmenu";
    node.tabIndex = -1;
    pop = { node, anchor, anchorId: (anchor && anchor.id) || "", confirm: "", extra: extra || null };
    node.addEventListener("keydown", menuKey);
    node.addEventListener("mousedown", e => e.stopPropagation());
    const r = anchor ? anchor.getBoundingClientRect() : { left: innerWidth, top: innerHeight - 32 };
    document.body.append(node);
    // above a button of the status bar, below one at the top of a page
    if (r.top > innerHeight / 2) {
      node.style.bottom = Math.max(4, innerHeight - r.top + 4) + "px";
      node.style.maxHeight = Math.max(160, r.top - 8) + "px";
    } else {
      node.style.top = r.bottom + 4 + "px";
      node.style.maxHeight = Math.max(160, innerHeight - r.bottom - 12) + "px";
    }
    node.style.left = Math.max(8, Math.min(r.left, innerWidth - node.offsetWidth - 8)) + "px";
    document.addEventListener("mousedown", outside, true);
    addEventListener("resize", leave);
    addEventListener("blur", leave);
    send("list");
    drawMenu();
  }

  /* ---------- messages of the window ---------- */
  function message(o) {
    switch (o && o.t) {
      case "modelsList":
        data = {
          engine: o.engine || null,
          memory: +o.memory || 0,
          models: Array.isArray(o.models) ? o.models : [],
          jobs: Array.isArray(o.jobs) ? o.jobs : [],
          look: o.look || null,
        };
        starting.clear();
        break;
      case "modelsFound":
        if (!search || o.rid !== search.rid) return;
        Object.assign(search, { loading: false, problem: o.problem || "", repos: o.repos || [] });
        // a pasted link names one model: show its files at once
        if (box && C.isLink(search.words) && search.repos.length === 1) return showRepo(search.repos[0].repo);
        break;
      case "modelsSize":
        if (!search || o.rid !== search.rid) return;
        search.sizes.set(o.repo, o);
        break;
      case "modelsFiles":
        if (!files || o.rid !== files.rid) return;
        Object.assign(files, {
          loading: false,
          problem: o.problem || "",
          files: o.files || [],
          skipped: +o.skipped || 0,
        });
        break;
      case "modelsSwitched": {
        const result = C.switchResult(o, models());
        switching = "";
        // the window says what runs now; show it before the next list
        if (data && data.engine && typeof o.back === "string") data.engine = { ...data.engine, model: o.back };
        if (pop) {
          outcome = result;
          if (o.ok) {
            toast(result.text, "ok");
            closeMenu(true);
          }
        } else if (box) said = result;
        else toast(result.text, result.bad ? "err" : "ok");
        break;
      }
      case "modelsAdded":
        if (o.ok) {
          added = String(o.id || "");
          said = { text: "Added." };
          if (box) showTab("mine");
        } else said = o.problem ? { text: C.problemText(o.problem), bad: true } : null;
        break;
      default:
        return;
    }
    draw();
    drawMenu();
  }

  window.ModelsUI = { open, message, menu };
})();
