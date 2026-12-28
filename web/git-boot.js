/* Git view, the part that is always loaded: opens the view, adds it to the file menu and the palette, marks changed files in the
   explorer. The view itself (git-model.js, git-view.js, git-view.css) loads when it is opened the first time. */
(() => {
  "use strict";
  const GITP = "git:view";
  window.GITP = GITP;

  let ready = null;
  function load() {
    if (!ready) {
      const css = document.createElement("link");
      css.rel = "stylesheet";
      css.href = "git-view.css";
      document.head.append(css);
      ready = loadScript("git-model.js")
        .then(() => loadScript("git-ask.js"))
        .then(() => loadScript("git-view.js"))
        .then(() => window.GitView)
        .catch(e => {
          ready = null;
          css.remove();
          toast("The Git view could not load: " + e);
          throw e;
        });
    }
    return ready;
  }

  // go = the page to show: {page: "log"} | {page: "commit", hash, path} | {page: "diff", path} | {page: "file", path} | {page: "blame", path, hash}
  let wanted = null;
  window.openGit = go => {
    wanted = go || null;
    openFile(GITP);
  };
  // app.js selectFile calls this for the pseudo path
  window.showGit = () =>
    load()
      .then(G => {
        if (V.path !== GITP) return;
        const go = wanted;
        wanted = null;
        G.show(go);
      })
      .catch(() => {});

  const canGit = path => !!path && !MPath.is(path) && ViewHdr.isFileTab(path);
  const menu0 = window.fileMenu;
  window.fileMenu = function (e, path, extra) {
    if (!canGit(path)) return menu0.apply(this, arguments);
    return menu0.call(this, e, path, add => {
      if (extra) extra(add);
      add("File history (git)", () => openGit({ page: "file", path }));
      add("Who changed each line (git)", () => openGit({ page: "blame", path }));
    });
  };
  const items0 = window.items;
  window.items = () => {
    const list = items0();
    list.push({ label: "Git history", hint: "commits and branches", fn: () => openGit({ page: "log" }) });
    if (canGit(V.path)) {
      const path = V.path;
      list.push({ label: "Git: history of this file", hint: leaf(path), fn: () => openGit({ page: "file", path }) });
      list.push({ label: "Git: who changed each line", hint: leaf(path), fn: () => openGit({ page: "blame", path }) });
    }
    return list;
  };

  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "git" && o.cwd) keepRepos(o);
    if (o && o.t === "gitView") {
      if (window.GitView) GitView.onHost(o);
      return;
    }
    const r = route0.apply(this, arguments);
    if (o && o.t === "gitTrusted" && o.ok && window.GitView) GitView.reload();
    if (o && o.t === "git") {
      mark();
      if (window.GitView) GitView.onRepos(o.cwd);
    }
    return r;
  };

  /* The projects of a folder: [{name, top, dir, branch, items, count, ok, why, ask, main}], undefined = not asked yet.
     dir = the same folder the way the explorer writes it, top = its real path. */
  const known = new Map(),
    KNOWN = 10;
  function keepRepos(o) {
    const l = [];
    if (o.top)
      l.push({
        ...{ name: leaf(o.top), top: o.top, dir: o.top, branch: o.branch, items: o.items, count: o.items.length },
        ...{ ok: o.ok, why: o.why, ask: o.ask, main: true },
      });
    for (const r of o.repos || []) l.push({ ...r, items: r.items || [], dir: joinP(o.cwd, Os.native(r.name)) });
    known.delete(o.cwd);
    known.set(o.cwd, l);
    if (known.size > KNOWN) known.delete(known.keys().next().value);
  }
  window.gitRepos = cwd => known.get(cwd);

  /* Letters behind changed files in the explorer. Only where git is already allowed: this never asks. */
  let marks = new Map(),
    branches = new Map(),
    sig = "";
  const low = p => (Os.mac ? p : p.toLowerCase());
  function mark() {
    const l = ((EX.git && gitRepos(EX.root)) || []).filter(r => r.ok),
      now = JSON.stringify(l.map(r => [r.dir, r.branch, r.items]));
    if (now === sig) return;
    sig = now;
    marks = new Map();
    branches = new Map();
    for (const r of l) {
      const stop = r.main ? r.dir.length : EX.root.length;
      if (!r.main) branches.set(low(r.dir), r.branch);
      for (const it of r.items) {
        const s = it.s === "??" ? "U" : it.s[0],
          full = joinP(r.dir, Os.native(it.p)).replace(/[\\/]$/, "");
        marks.set(low(full), s);
        for (let d = dirOf(full); d.length > stop && !marks.has(low(d)); d = dirOf(d)) marks.set(low(d), "•");
      }
    }
    if (EX.panel === "files") exRender();
  }
  const WORDS = {
    M: "Changed",
    A: "Added",
    D: "Deleted",
    R: "Renamed",
    U: "New, not in git yet",
    "•": "Something in here changed",
  };
  window.gitMark = (row, full) => {
    const br = branches.size && branches.get(low(full));
    if (br) {
      const b = document.createElement("span");
      b.className = "gbr";
      b.textContent = b.title = cleanText(br, 100);
      row.append(b);
    }
    const s = marks.size && marks.get(low(full));
    if (!s) return;
    const m = document.createElement("span");
    m.className = "gs " + (s === "U" ? "Q" : s === "•" ? "M" : s);
    m.textContent = s;
    m.title = WORDS[s] || "Changed";
    row.append(m);
  };
})();
