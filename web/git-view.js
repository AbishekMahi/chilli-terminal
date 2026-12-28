/* The Git view in the viewer pane. Pages: log (all commits with a graph), file (commits of one file), commit, diff (a file on disk
   against the last commit), blame (who changed each line). The program answers in app/GitHistoryHost.cs. */
window.GitView = (() => {
  "use strict";
  const { layout, width, parseDiff, age, splitLines } = GitModel;
  const COLORS = 7,
    LANE = 14,
    ROW = 30,
    EDGE = 8,
    MAX_LANES = 14,
    MAX_LINES = 4000,
    BLAME_LINE = 20,
    HL_MAX = 150000;
  const WHY = {
    big: "This is too large to show here.",
    slow: "Git took too long to answer.",
    failed: "Git could not answer. The file may not be in git yet.",
  };
  const LETTER = { M: "changed", A: "added", D: "deleted", R: "renamed", C: "copied", T: "changed" };

  const el = (tag, cls, text) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text !== undefined) e.textContent = text;
    return e;
  };
  const button = (cls, text, fn, title) => {
    const b = el("button", cls, text);
    b.type = "button";
    b.onclick = fn;
    if (title) b.title = title;
    return b;
  };
  const cwd = () => (EX.root && !MPath.is(EX.root) ? EX.root : active && !active.machine ? active.cwd : "");
  const when = sec => new Date(sec * 1000).toLocaleString();
  const name = p => p.split("/").pop();
  const folder = p => (p.includes("/") ? p.slice(0, p.lastIndexOf("/")) : "");

  let base = "",
    page = { page: "log" },
    back = [],
    root = null,
    body = null,
    askBox = null,
    turn = 0;
  const waiting = new Map();

  function ask(op, more, done) {
    const rid = EX.rid++,
      mine = turn;
    waiting.set(rid, o => {
      if (mine === turn && V.path === GITP) done(o);
    });
    J({ t: "gitView", op, rid, cwd: base, ...more });
  }
  function onHost(o) {
    const f = waiting.get(o.rid);
    waiting.delete(o.rid);
    if (f) f(o);
  }

  // true when the answer holds data; else the reason is shown
  function good(o, box) {
    if (o.ok) return true;
    box.textContent = "";
    if (o.ask) gitTrustAsk(box, o.ask);
    else box.append(el("p", "gvnote", reason(o)));
    return false;
  }
  function reason(o) {
    if (o.noGit) return "Git is not installed on this computer.";
    if (!o.top && !o.why) return "This folder is not in a git repository.";
    return WHY[o.why] || exGitWhy(o.why);
  }

  /* ---------- pages ---------- */
  // The folder itself when it is in a repository, otherwise the project chosen last or the first one in it.
  const picked = new Map();
  let home = "";
  function start(here) {
    const l = gitRepos(here);
    if (!l) {
      if (here) J({ t: "git", rid: EX.rid++, cwd: here });
      return here;
    }
    const last = l.find(r => r.top === picked.get(here));
    return last ? last.top : !l.length || l[0].main ? here : l[0].top;
  }
  const low = p => (Os.mac ? p : p.toLowerCase());
  // the project the shown folder belongs to: the innermost one
  function shownRepo() {
    const at = low(base);
    return (gitRepos(home) || [])
      .filter(r =>
        [r.top, r.dir].some(t => at === low(t) || /^[\\/]/.test(at.startsWith(low(t)) ? at.slice(t.length) : "")),
      )
      .sort((x, y) => y.top.length - x.top.length)[0];
  }
  function picker() {
    const l = gitRepos(home) || [],
      now = shownRepo();
    if (l.length < 2 || !now) return null;
    const s = el("select", "gvrepo");
    s.setAttribute("aria-label", "Project");
    s.title = cleanText(now.top, 600);
    for (const r of l) {
      const o = el("option", "", cleanText(r.name, 200));
      o.value = r.top;
      o.selected = r === now;
      s.append(o);
    }
    s.onchange = () => {
      picked.set(home, s.value);
      base = s.value;
      page = { page: "log" };
      back = [];
      draw();
      const again = root.querySelector(".gvrepo");
      if (again) again.focus();
    };
    return s;
  }
  // the projects of a folder are known now
  function onRepos(cwd) {
    if (V.path !== GITP || !root || cwd !== home) return;
    const bar = root.querySelector(".gvbar");
    if (base === home && page.page === "log" && start(home) !== base) {
      base = start(home);
      draw();
    } else if (page.page === "log" && bar && !bar.querySelector(".gvrepo")) {
      const p = picker();
      if (p) bar.prepend(p);
    }
  }

  function show(go) {
    const here = cwd();
    if (go) {
      const file = go.path && /^([a-z]:[\\/]|\/)/i.test(go.path) ? dirOf(go.path) : "",
        want = file || go.repo || start(here);
      if (go.repo) picked.set(here, go.repo);
      if (root && root.isConnected && !file && want === base) back.push(page);
      else back = [];
      base = want;
      page = go;
    } else if (here !== home && !(page.path && base)) {
      base = start(here);
      page = { page: "log" };
      back = [];
    }
    home = here;
    draw();
  }
  function open(go) {
    back.push({ ...page, top: body ? body.scrollTop : 0 });
    page = go;
    draw();
  }
  function goBack() {
    page = back.pop() || { page: "log" };
    draw();
  }
  function reload() {
    if (V.path === GITP && root) draw();
  }

  function draw() {
    turn++;
    waiting.clear();
    const box = $("#vb");
    box.textContent = "";
    box.classList.add("full");
    root = el("div", "gv");
    const bar = el("div", "gvbar");
    body = el("div", "gvbody");
    askBox = el("div", "gvask");
    root.append(bar, body, askBox);
    box.append(root);
    if (back.length || page.page !== "log") bar.append(button("pill", back.length ? "Back" : "All commits", goBack));
    const p = page.page === "log" && picker();
    if (p) bar.append(p);
    bar.append(el("h3", "", title()));
    bar.lastChild.title = bar.lastChild.textContent;
    if (!base) {
      body.append(el("p", "gvnote", "Open a folder on this computer to see its git history."));
      return;
    }
    body.append(el("p", "gvnote", "Loading…"));
    ({ log: drawLog, file: drawLog, commit: drawCommit, diff: drawDiff, blame: drawBlame })[page.page](bar);
  }
  const title = () =>
    ({
      log: "History",
      file: "History of " + leaf(page.path || ""),
      commit: "Commit " + (page.hash || "").slice(0, 8),
      diff: "Changes in " + leaf(page.path || ""),
      blame: "Who changed " + leaf(page.path || ""),
    })[page.page];
  const refreshButton = () => {
    const b = button("ib", "", draw, "Load again");
    b.innerHTML = svg("refresh");
    b.setAttribute("aria-label", "Load again");
    return b;
  };
  // goes back to where the list was before a commit was opened
  const restore = () => {
    if (page.top) {
      body.scrollTop = page.top;
      page.top = 0;
    }
  };

  /* ---------- history ---------- */
  function drawLog(bar) {
    const file = page.page === "file" ? page.path : "",
      list = el("div");
    let commits = [],
      state = null,
      more = false,
      find = page.find || "";
    const search = el("input");
    search.type = "search";
    search.placeholder = "Find a commit";
    search.value = find;
    search.setAttribute("aria-label", "Find a commit by message, author or number");
    search.oninput = () => {
      find = page.find = search.value;
      paint();
    };
    bar.append(search, refreshButton());

    const hit = c => {
      const q = find.trim().toLowerCase();
      return !q || (c.s + "\n" + c.a + "\n" + c.h).toLowerCase().includes(q);
    };
    function paint() {
      list.textContent = "";
      const plain = !!file || !!find.trim(),
        shown = commits.filter(hit);
      for (const c of shown)
        list.append(commitRow(c, !plain, () => open({ page: "commit", hash: c.h, path: file ? c.f : "" })));
      if (!shown.length) list.append(el("p", "gvnote", commits.length ? "No commit matches." : "No commits yet."));
      if (more)
        list.append(
          button("pill gvmore", "Show older commits", e => {
            e.target.disabled = true;
            fetch();
          }),
        );
    }
    function fetch() {
      ask("log", { path: file, ref: page.ref || "", skip: commits.length }, o => {
        if (!good(o, body)) return;
        const d = o.data;
        if (!file) {
          const g = layout(d.commits, state);
          state = g.state;
          d.commits.forEach((c, i) => {
            c.row = g.rows[i];
          });
        }
        if (!commits.length) {
          body.textContent = "";
          body.append(list);
          if ((d.refs && d.refs.length > 1) || page.ref) branches(d.refs || []);
        }
        commits = commits.concat(d.commits);
        more = d.more;
        paint();
        restore();
      });
    }
    function branches(refs) {
      const s = el("select");
      s.setAttribute("aria-label", "Branch");
      s.append(new Option("All branches", ""));
      for (const r of refs) s.append(new Option(cleanText(r.replace(/^refs\/(heads|remotes)\//, ""), 100), r));
      s.value = page.ref || "";
      s.onchange = () => {
        page = { page: "log", ref: s.value, find };
        draw();
      };
      search.before(s);
    }
    fetch();
  }

  const color = i => "var(--g" + (i % COLORS) + ")";
  function graph(row) {
    // as wide as the lines of this row need
    const lanes = Math.min(MAX_LANES, width([row]));
    const x = i => EDGE + Math.min(i, MAX_LANES - 1) * LANE,
      mid = ROW / 2,
      dot = x(row.col);
    const line = (d, c) => '<path d="' + d + '" stroke="' + color(c) + '"/>';
    let s = "";
    for (const [i, c] of row.pass) s += line("M" + x(i) + " 0V" + ROW, c);
    for (const [i, c] of row.up)
      s += line(
        i === row.col
          ? "M" + dot + " 0V" + mid
          : "M" + x(i) + " 0C" + x(i) + " " + mid + " " + dot + " 4 " + dot + " " + mid,
        c,
      );
    for (const [i, c] of row.down)
      s += line(
        i === row.col
          ? "M" + dot + " " + mid + "V" + ROW
          : "M" + dot + " " + mid + "C" + dot + " " + (ROW - 4) + " " + x(i) + " " + mid + " " + x(i) + " " + ROW,
        c,
      );
    return (
      '<svg style="width:' +
      (lanes * LANE + 4) +
      'px" aria-hidden="true">' +
      s +
      '<circle cx="' +
      dot +
      '" cy="' +
      mid +
      '" r="4" fill="' +
      color(row.color) +
      '" stroke="var(--panel)"/></svg>'
    );
  }
  function refChip(r) {
    if (r === "*") return el("span", "gvr here", "you are here");
    const here = r[0] === "*",
      label = here ? r.slice(1) : r.slice(2),
      chip = el("span", "gvr" + (here ? " here" : r[0] === "t" ? " tag" : r[0] === "r" ? " far" : ""), label);
    chip.title =
      (here
        ? "The branch you are on: "
        : r[0] === "t"
          ? "Tag: "
          : r[0] === "r"
            ? "Branch on the server: "
            : "Branch: ") + label;
    return chip;
  }
  function commitRow(c, lines, go) {
    const b = button("gvc" + (c.r.some(r => r[0] === "*") ? " now" : ""), "", go, c.s + "\n" + c.a + ", " + when(c.d));
    if (lines) b.innerHTML = graph(c.row);
    else b.style.paddingLeft = "12px";
    for (const r of c.r.slice(0, 3)) b.append(refChip(r));
    b.append(
      el("span", "gvs", c.s),
      el("span", "gva", c.a),
      el("span", "gvh", c.h.slice(0, 8)),
      el("span", "gvd", age(c.d)),
    );
    return b;
  }

  /* ---------- one commit ---------- */
  function drawCommit(bar) {
    const { hash, path } = page;
    bar.append(
      button(
        "pill",
        "Copy number",
        () => {
          navigator.clipboard.writeText(hash);
          toast("Copied", "ok");
        },
        hash,
      ),
    );
    ask("commit", { hash }, o => {
      if (!good(o, body)) return;
      const { commit: c, message, files, count } = o.data,
        [subject, ...rest] = message.split("\n"),
        info = el("div", "gvi"),
        by = el("div", "by");
      body.textContent = "";
      by.append(el("span", "", c.a), el("span", "", when(c.d) + " (" + age(c.d) + ")"), ...c.r.map(refChip));
      c.p.forEach((p, i) =>
        by.append(
          button("gvl", (c.p.length > 1 ? "parent " + (i + 1) + " " : "parent ") + p.slice(0, 8), () =>
            open({ page: "commit", hash: p }),
          ),
        ),
      );
      info.append(el("h4", "", subject || "(no message)"), by);
      if (rest.join("").trim()) info.append(el("pre", "", rest.join("\n").trim()));
      body.append(
        info,
        el(
          "div",
          "gvsum",
          count === 1
            ? "1 file changed"
            : count + " files changed" + (count > files.length ? ", the first " + files.length + " are listed" : ""),
        ),
      );
      for (const f of files) {
        const row = fileRow(f, hash);
        body.append(row);
        if (f.p === path || files.length === 1) row.firstChild.click();
        if (f.p === path && files.length > 1) row.scrollIntoView({ block: "start" });
      }
      restore();
    });
  }
  function fileRow(f, hash) {
    const row = el("div", "gvf"),
      nm = el("span", "nm", name(f.p)),
      nums = el("span", "gvn"),
      mark = el("span", "gs " + f.s, f.s);
    let box = null;
    const b = button(
      "",
      "",
      () => {
        if (box) {
          box.remove();
          box = null;
        } else {
          box = el("div");
          row.append(box);
          fill();
        }
        b.setAttribute("aria-expanded", String(!!box));
        b.firstChild.outerHTML = svg(box ? "down" : "right");
      },
      f.old ? f.old + " → " + f.p : f.p,
    );
    b.setAttribute("aria-expanded", "false");
    b.innerHTML = svg("right");
    mark.title = LETTER[f.s] || "changed";
    nm.append(el("small", "", f.old ? "was " + f.old : folder(f.p)));
    if (f.bin) nums.textContent = "not text";
    else nums.append(el("span", "p", "+" + f.add), el("span", "m", "−" + f.del));
    b.append(mark, nm, nums);
    row.append(b);
    function fill() {
      const acts = el("div", "gvacts"),
        into = el("div", "", "");
      acts.append(button("pill", "History of this file", () => open({ page: "file", path: f.p })));
      if (f.s !== "D" && !f.bin)
        acts.append(button("pill", "Who changed each line", () => open({ page: "blame", path: f.p, hash })));
      into.append(el("p", "gvnote", "Loading…"));
      box.append(acts, into);
      ask("diff", { hash, path: f.p, old: f.old || "" }, o => {
        if (into.isConnected && good(o, into)) drawPatch(into, o.data.text, f.p, { repo: o.top, hash });
      });
    }
    return row;
  }

  /* ---------- differences ---------- */
  async function code(text, path) {
    const lang = langOf(path);
    if (lang && text.length < HL_MAX)
      try {
        await hlLib();
        if (hljs.getLanguage(lang))
          return splitLines(hljs.highlight(text, { language: lang, ignoreIllegals: true }).value); // hljs escapes the text itself
      } catch (e) {
        /* plain text then */
      }
    return null;
  }
  async function drawPatch(into, text, path, of) {
    const { binary, hunks } = parseDiff(text),
      box = el("div", "gvx"),
      all = el("div");
    if (!hunks.length) {
      into.textContent = "";
      into.append(
        el("p", "gvnote", binary ? "This file is not text, so its content is not shown." : "No text changed."),
      );
      return;
    }
    let left = MAX_LINES;
    const rows = [];
    for (const h of hunks) {
      if (left <= 0) break;
      const lines = h.lines.slice(0, left),
        html = await code(lines.map(l => l.s).join("\n"), path);
      left -= h.lines.length;
      all.append(
        el("div", "hk", "Line " + (lines[0] ? lines[0].b || lines[0].a : 1) + (h.title ? "  " + h.title : "")),
      );
      lines.forEach((l, i) => {
        const r = el("div", "l" + (l.k === "+" ? " add" : l.k === "-" ? " del" : "")),
          c = el("code");
        if (html) c.innerHTML = html[i];
        else c.textContent = l.s;
        r.append(el("i", "", l.a || ""), el("i", "", l.b || ""), el("b", "", l.k === "-" ? "−" : l.k), c);
        all.append(r);
        rows.push({ el: r, line: l });
      });
    }
    if (!into.isConnected) return;
    into.textContent = "";
    box.append(all);
    into.append(box);
    // a path of the file tree becomes the path inside the repository
    const top = String(of.repo || "").replace(/\\/g, "/"),
      file = path.replace(/\\/g, "/"),
      inside = top && file.toLowerCase().startsWith(top.toLowerCase() + "/") ? file.slice(top.length + 1) : file;
    GitAsk.attach({ box, rows, host: askBox, file: inside, repo: of.repo || base, hash: of.hash });
    if (left < 0) into.append(el("p", "gvnote", "Only the first " + MAX_LINES + " lines are shown."));
  }
  function drawDiff(bar) {
    const { path } = page;
    bar.append(
      button("pill", "Open file", () => openFile(path)),
      button("pill", "History", () => open({ page: "file", path })),
      refreshButton(),
    );
    ask("diff", { path }, o => {
      if (good(o, body)) drawPatch(body, o.data.text, path, { repo: o.top, hash: "" });
    });
  }

  /* ---------- who changed each line ---------- */
  function drawBlame(bar) {
    const { path, hash } = page;
    if (!hash) bar.append(button("pill", "Open file", () => openFile(path)));
    bar.append(button("pill", "History", () => open({ page: "file", path })));
    ask("blame", { path, hash: hash || "" }, async o => {
      if (!good(o, body)) return;
      const { commits, who, text, more } = o.data,
        mine = turn,
        html = await code(text.join("\n"), path);
      if (mine !== turn) return;
      body.textContent = "";
      if (!who.length) {
        body.append(el("p", "gvnote", "The file is empty."));
        return;
      }
      const times = commits.map(c => c.d).filter(Boolean),
        min = Math.min(...times),
        span = Math.max(1, Math.max(...times) - min),
        all = el("div");
      for (let i = 0; i < who.length;) {
        let j = i;
        while (j < who.length && who[j] === who[i]) j++;
        const c = commits[who[i]],
          block = el("div", "gvb"),
          w = button(
            "gvw",
            "",
            () => c.h && open({ page: "commit", hash: c.h, path: c.f }),
            c.s + "\n" + c.a + (c.h ? ", " + when(c.d) : ""),
          );
        // newer lines have a stronger edge
        block.style.setProperty(
          "--age",
          "color-mix(in srgb,var(--accent) " +
            (c.h ? Math.round(15 + (85 * (c.d - min)) / span) : 100) +
            "%,var(--line2))",
        );
        block.style.containIntrinsicHeight = (j - i) * BLAME_LINE + "px";
        const first = el("span", "", c.a + " ");
        first.append(el("small", "", c.h ? age(c.d) : "not saved in git"));
        w.append(first);
        if (j - i > 1) w.append(el("span", "", c.s));
        const no = el("pre", "no", Array.from({ length: j - i }, (_, k) => i + k + 1).join("\n")),
          src = el("pre");
        if (html) src.innerHTML = html.slice(i, j).join("\n");
        else src.textContent = text.slice(i, j).join("\n");
        block.append(w, no, src);
        all.append(block);
        i = j;
      }
      body.append(all);
      if (more) body.append(el("p", "gvnote", "Only the first " + who.length + " lines are shown."));
      restore();
    });
  }
  return { show, reload, onRepos, onHost };
})();
