// The file explorer: files of the session's folder, changed files (git), and finding a file by name.
"use strict";
const EX = {
  panel: "files",
  open: new Set(),
  cache: {},
  sig: {},
  err: {},
  more: {},
  root: "",
  git: null,
  res: null,
  rid: 1,
  q: "",
};
// EX.pin = a folder opened from a link. It stays while the same session is in the same folder; without a session until one opens.
const pinned = () =>
  EX.pin && (active ? EX.pin.tab === active.id && EX.pin.cwd === active.cwd : EX.pin.tab == null) ? EX.pin.path : "";
const exRoot = () => pinned() || (active && active.machine ? active.machine.root || "" : exLocal());
const exLocal = () => (active && active.cwd) || (CFG.projects[0] && CFG.projects[0].path) || HOME;
function openFolder(p) {
  EX.pin = { path: p, tab: active ? active.id : null, cwd: active ? active.cwd : null };
  EX.panel = "files";
  $$("#eh [data-p]").forEach(x => x.classList.toggle("on", x.dataset.p === "files"));
  EX.go = p;
  EX.root = "";
  EX.open = new Set();
  showExp = true;
  if (NARROW()) showSide = false;
  applyLayout();
  toast("Folder: " + farShow(p), "");
}
function unpinFolder() {
  EX.pin = null;
  EX.root = "";
  EX.open = new Set();
  exReload();
}
window.openFolder = openFolder;
// Every session has its own explorer: open or closed, its page, the open folders and the search.
let exStart = null; // how it was when the window opened, for a session that is new here
const exFresh = o => ({ on: !!exStart, panel: "files", root: "", open: new Set(), pin: null, q: "", res: null, ...o });
function exLeave(t) {
  if (exStart === null) exStart = !!showExp;
  if (t)
    t.exs = {
      on: !!showExp,
      panel: EX.panel === "search" ? "files" : EX.panel,
      root: EX.root,
      open: EX.open,
      pin: EX.pin,
      q: EX.q,
      res: EX.res,
    };
}
function exEnter(t) {
  const s = t.exs || exFresh({ pin: EX.pin && EX.pin.tab == null ? EX.pin : null });
  t.exs = null;
  EX.pin = s.pin;
  EX.panel = s.panel;
  EX.q = s.q;
  EX.res = s.res;
  EX.sRid = 0; // an answer that is still on its way belongs to the other session
  $$("#eh [data-p]").forEach(x => x.classList.toggle("on", x.dataset.p === s.panel));
  const other = s.on !== !!showExp;
  showExp = s.on;
  EX.open = s.open;
  EX.want = s.root; // the open folders belong to this root
  if (EX.root && EX.root === s.root && s.root === exRoot()) {
    if (showExp && !other) {
      EX.open.forEach(p => EX.cache[p] || exLoad(p));
      exRender();
    }
  } else {
    EX.root = "";
    EX.git = null;
    exSync();
  }
  if (other) applyLayout();
}
function exSync() {
  if (!showExp) return;
  const r = exRoot();
  if (!r && active && active.machine && EX.root !== "") {
    EX.root = "";
    exRender();
    return;
  }
  // changing the session never connects to a machine
  if (MPath.is(r) && r !== EX.root && EX.go !== r && !(Machines.get(MPath.parse(r).mid) || {}).connected) {
    EX.root = "";
    exRender();
    return;
  }
  if (r && r !== EX.root) {
    EX.go = "";
    EX.root = r;
    if (EX.want !== r) EX.open = new Set();
    EX.want = "";
    EX.cache = {};
    EX.sig = {};
    EX.err = {};
    EX.more = {};
    EX.git = null;
    exLoad(r);
    EX.open.forEach(p => exLoad(p));
    if (EX.panel !== "search") exGit();
  }
}
// The program watches the root and the open folders (at most 20) and sends a new list when something changes. Folders it cannot
// watch, such as network drives, are read again every 5 s while the window has the focus.
function exShown() {
  if (!showExp || !EX.root) return [];
  const out = [EX.root],
    r = lowP(EX.root);
  for (const d of EX.open) {
    let p = d,
      ok = true;
    while (lowP(p) !== r) {
      const up = dirOf(p);
      if (up === p || !up) {
        ok = false;
        break;
      }
      p = up;
      if (lowP(p) !== r && !EX.open.has(p)) {
        ok = false;
        break;
      }
    }
    if (ok) out.push(d);
  }
  return out;
}
function exWatch() {
  const want = exShown(),
    key = want.join("|");
  if (key === EX.wkey) return;
  EX.wkey = key;
  EX.want = want;
  J({ t: "watch", paths: want.filter(p => !MPath.is(p)) });
}
function onWatching(o) {
  const ok = new Set((o.paths || []).map(lowP));
  EX.poll = new Set((EX.want || []).filter(p => !MPath.is(p) && !ok.has(lowP(p))));
}
function exPoll() {
  if (!showExp || !EX.root || !document.hasFocus() || EX.panel === "search" || !EX.poll || !EX.poll.size) return;
  for (const d of EX.poll) exLoad(d);
}
setInterval(exPoll, 5000);
addEventListener("focus", () => setTimeout(exPoll, 100));
function exLoad(p) {
  J({ t: "ls", rid: EX.rid++, path: p });
}
function exReload() {
  if (!showExp) return;
  const r = exRoot();
  if (!EX.root && EX.want !== r) EX.open = new Set();
  EX.root = r;
  if (!EX.root) return exRender();
  exLoad(EX.root);
  EX.open.forEach(p => exLoad(p));
  if (EX.panel !== "search") exGit(true);
  exRender();
}
// One question at a time for a folder: with many projects an answer can take longer than the next change on the disk.
const GIT_WAIT_MS = 30000;
let exAsked = null;
function exGit(fresh) {
  if (MPath.is(EX.root)) return;
  if (exAsked && exAsked.cwd === EX.root && performance.now() - exAsked.at < GIT_WAIT_MS) {
    exAsked.again = true;
    exAsked.fresh = exAsked.fresh || !!fresh;
    return;
  }
  exAsked = { cwd: EX.root, rid: EX.rid++, at: performance.now() };
  J({ t: "git", rid: exAsked.rid, cwd: EX.root, fresh: !!fresh });
}
function onGitState(o) {
  const a = exAsked && exAsked.rid === o.rid ? exAsked : null;
  if (a) exAsked = null;
  if (o.cwd !== EX.root) return; // for a folder that is no longer shown
  EX.git = o;
  if (EX.panel === "changes") exRender();
  if (a && a.again) exGit(a.fresh);
}
$$("#eh [data-p]").forEach(
  b =>
    (b.onclick = () => {
      EX.panel = b.dataset.p;
      $$("#eh [data-p]").forEach(x => x.classList.toggle("on", x === b));
      if (EX.panel === "changes") exGit();
      exRender();
    }),
);
$("#eRef").onclick = exReload;
function mkRow(cls) {
  const r = document.createElement("div");
  r.className = "row " + (cls || "");
  return r;
}
function addIcon(r, name) {
  const i = document.createElement("span");
  i.innerHTML = svg(name);
  i.firstChild.setAttribute("class", "ch");
  r.appendChild(i.firstChild);
}
function atBtn(r, full) {
  if (MPath.is(full)) return;
  const a = document.createElement("button");
  a.className = "at";
  a.textContent = "@";
  a.title = "Insert path into the session";
  a.onclick = e => {
    e.stopPropagation();
    const rel = full.toLowerCase().startsWith(EX.root.toLowerCase())
      ? full.slice(EX.root.length).replace(/^[\\/]+/, "")
      : full;
    send("@" + rel.replace(/\\/g, "/") + " ");
  };
  r.appendChild(a);
}
function nm(r, text) {
  const n = document.createElement("span");
  n.className = "nm";
  n.textContent = text;
  r.appendChild(n);
}
// Long lists: only rows near the view exist, two empty blocks stand for the rest.
const EXV = 300;
let exRows = null,
  exWin = "";
function exDrawWindow(force, st) {
  const b = $("#eb");
  if (!exRows) return;
  const h = EX.rowH || 26,
    top = Math.max(0, (st == null ? b.scrollTop : st) - exRows.y0);
  // built again only when the view comes near the edge of what is built
  const first = Math.floor(top / h),
    vis = Math.ceil(b.clientHeight / h),
    n = exRows.L.length;
  if (!force && exRows.s != null && first >= exRows.s + 10 && first + vis <= exRows.e - 10) return;
  // rows near the view are kept, so that moving on builds only the new ones
  const B = 40,
    s = Math.max(0, Math.floor(first / B) * B - B),
    e = Math.min(n, Math.ceil((first + vis) / B) * B + B),
    key = s + ":" + e;
  if (!force && key === exWin) return;
  exWin = key;
  exRows.s = s;
  exRows.e = e;
  const box = exRows.box,
    C = exRows.cache || (exRows.cache = new Map());
  for (const k of C.keys()) if (k < s - 4 * B || k >= e + 4 * B) C.delete(k);
  const a = exRows.top || (exRows.top = document.createElement("div")),
    z = exRows.bot || (exRows.bot = document.createElement("div"));
  a.style.height = s * h + "px";
  z.style.height = (n - e) * h + "px";
  const kids = [a];
  for (let i = s; i < e; i++) {
    let r = C.get(i);
    if (!r) {
      r = exRows.L[i]();
      C.set(i, r);
    }
    kids.push(r);
  }
  kids.push(z);
  box.replaceChildren(...kids);
}
let exScrollRaf = 0;
$("#eb").addEventListener(
  "scroll",
  () => {
    if (exRows && !exScrollRaf)
      exScrollRaf = requestAnimationFrame(() => {
        exScrollRaf = 0;
        exDrawWindow();
      });
  },
  { passive: true },
);
// Why the program did not ask git although the user allowed it (app/RepoCheck.cs, app/GitSafe.cs): the git settings of a folder made
// by someone else can start programs.
const EXWHY = {
  network: "this folder's git settings point to a place on the network",
  elsewhere: "this folder's git settings point to a different folder",
  filter: "this folder's git settings start a program that Chilli cannot switch off",
  unclear: "this folder's git settings could not be checked",
};
function exGitWhy(w) {
  if (w === "late") return "Git took too long here. Press refresh to try again.";
  return w === "big"
    ? "Too many changes to list here. Use git in the terminal."
    : EXWHY[w]
      ? "Changes are not shown: " + EXWHY[w] + ". Use git in the terminal."
      : w === "failed"
        ? "Git could not list the changes here. Try git status in the terminal."
        : "Not a git folder";
}
function exHistory(go) {
  const hb = document.createElement("button");
  hb.className = "pill gitHist";
  hb.textContent = "History";
  hb.title = "All commits and branches";
  hb.onclick = e => {
    e.stopPropagation();
    openGit(go);
  };
  return hb;
}
function exChanged(b, items, dir, count) {
  if (!items.length) exNote(b, "No changes");
  for (const it of items) {
    const r = mkRow();
    const g = document.createElement("span");
    const c = it.s === "??" ? "Q" : it.s[0];
    g.className = "gs " + c;
    g.textContent = it.s === "??" ? "U" : c;
    r.appendChild(g);
    nm(r, it.p);
    const full = joinP(dir, Os.native(it.p));
    r.title = it.p + (it.s === "??" ? "" : "  (click: what changed)");
    r.onclick = () => (it.s === "??" ? openFile(full) : openGit({ page: "diff", path: full }));
    r.oncontextmenu = e => {
      e.preventDefault();
      fileMenu(e, full);
    };
    atBtn(r, full);
    b.appendChild(r);
  }
  if (count > items.length) exNote(b, "Only the first " + items.length + " of " + count + " are shown");
}
// The open folder holds more than its own repository: one section for each project, the folder itself first.
const exFold = new Map(); // folder of the project > open or closed by the user
function exProjects(b) {
  const all = gitRepos(EX.root) || [],
    ready = all.filter(r => !r.ask);
  ready.sort((x, y) => !!y.main - !!x.main || !!y.count - !!x.count);
  for (const p of ready) {
    const open = exFold.has(p.top) ? exFold.get(p.top) : p.count > 0 || !p.ok,
      h = mkRow("gproj"),
      name = cleanText(p.name, 200);
    addIcon(h, open ? "down" : "right");
    nm(h, name);
    const br = document.createElement("span");
    br.className = "gbr";
    br.textContent = cleanText(p.branch || "", 100);
    const n = document.createElement("span");
    n.className = "gcount";
    n.textContent = p.count || "";
    n.title = p.count + (p.count === 1 ? " change" : " changes");
    h.append(br, n);
    if (p.ok) h.append(exHistory({ page: "log", repo: p.top }));
    h.title = cleanText(p.top, 600) + (p.branch ? "\n" + br.textContent : "");
    h.tabIndex = 0;
    h.setAttribute("role", "button");
    h.setAttribute("aria-expanded", String(open));
    h.setAttribute("aria-label", [name, br.textContent, p.ok ? n.title : ""].filter(Boolean).join(", "));
    h.onclick = () => {
      exFold.set(p.top, !open);
      exRender();
      const again = [...$$("#eb .gproj")].find(x => x.dataset.top === p.top);
      if (again) again.focus();
    };
    h.dataset.top = p.top;
    h.onkeydown = e => {
      if (e.target !== h || (e.key !== "Enter" && e.key !== " ")) return;
      e.preventDefault();
      h.onclick();
    };
    b.appendChild(h);
    if (!open) continue;
    if (p.ok) exChanged(b, p.items, p.dir, p.count);
    else exNote(b, exGitWhy(p.why));
  }
  const asks = all.filter(r => r.ask);
  if (asks.length === 1) gitTrustAsk(b, asks[0].ask);
  else if (asks.length) gitTrustMany(b, asks);
  if (EX.git.more) exNote(b, "There may be more projects here. Open a folder further inside to see them.");
}
function exRender() {
  exWatch();
  const b = $("#eb");
  if (!showExp) return;
  const keep = b.scrollTop;
  b.textContent = "";
  exRows = null;
  exWin = "";
  if (EX.panel === "files") {
    if (!EX.root) {
      if (!window.Machines || !Machines.emptyRoot(b)) exNote(b, "No folder yet");
      return;
    }
    const far = MPath.is(EX.root);
    const rr = mkRow("root");
    addIcon(rr, "down");
    nm(rr, far ? MPath.parse(EX.root).path + " · " + Machines.nameOf(MPath.parse(EX.root).mid) : leaf(EX.root));
    rr.title = far ? farShow(EX.root) : EX.root;
    if (!far) rr.onclick = () => J({ t: "reveal", path: EX.root });
    b.appendChild(rr);
    if (far) Machines.rootButtons(rr);
    if (EX.err[EX.root]) {
      exNote(b, EX.err[EX.root]);
      return;
    }
    if (pinned()) {
      if (!far) rr.title = EX.root + osT("  (click: reveal in Windows Explorer)");
      const bk = document.createElement("button");
      bk.className = "at";
      bk.id = "exBack";
      bk.textContent = "↩";
      bk.title = "Back to the session folder";
      bk.setAttribute("aria-label", "Back to the session folder");
      bk.style.opacity = "1";
      bk.onclick = e => {
        e.stopPropagation();
        unpinFolder();
      };
      rr.appendChild(bk);
    }
    // one function for each row: a row is built when it comes into view
    const L = [];
    const walk = (p, depth) => {
      const items = EX.cache[p];
      if (!items) {
        L.push(() => {
          const l = mkRow("dim");
          l.style.paddingLeft = 8 + depth * 14 + "px";
          nm(l, "loading…");
          return l;
        });
        return;
      }
      if (!items.length && depth === 0) {
        L.push(() => {
          const n = document.createElement("div");
          n.className = "note";
          n.textContent = "Empty folder";
          return n;
        });
        return;
      }
      for (const it of items) {
        const full = joinP(p, it.n);
        if (it.x) {
          L.push(() => {
            const r = mkRow("dim");
            r.style.paddingLeft = 22 + depth * 14 + "px";
            addIcon(r, "file");
            nm(r, cleanText(it.n, 200));
            r.title = "This name holds characters that can trick you, so Chilli does not open it.";
            return r;
          });
          continue;
        }
        if (it.d) {
          const o = EX.open.has(full);
          L.push(() => {
            const r = mkRow();
            r.style.paddingLeft = 8 + depth * 14 + "px";
            addIcon(r, o ? "down" : "right");
            folderBadge(r, it.n, o);
            nm(r, it.n);
            r.onclick = () => {
              if (o) EX.open.delete(full);
              else {
                EX.open.add(full);
                if (!EX.cache[full]) exLoad(full);
              }
              exRender();
            };
            r.appendChild(document.createElement("span"));
            dragPath(r, full, true);
            gitMark(r, full);
            atBtn(r, full);
            return r;
          });
          if (o) walk(full, depth + 1);
        } else
          L.push(() => {
            const r = mkRow();
            r.style.paddingLeft = 8 + depth * 14 + "px";
            const sp = document.createElement("span");
            sp.style.width = "14px";
            sp.style.flex = "none";
            r.appendChild(sp);
            fileBadge(r, it.n);
            nm(r, it.n);
            r.title = far ? farShow(full) : full;
            r.onclick = () => openFile(full);
            dragPath(r, full);
            gitMark(r, full);
            atBtn(r, full);
            return r;
          });
      }
      if (EX.more[p])
        L.push(() => {
          const l = mkRow("dim");
          nm(l, "Only the first " + items.length + " are shown");
          return l;
        });
    };
    walk(EX.root, 0);
    if (L.length <= EXV) {
      for (const f of L) b.appendChild(f());
      b.scrollTop = keep;
      return;
    }
    const box = document.createElement("div");
    b.appendChild(box);
    EX.rowH = rr.offsetHeight || 26;
    exRows = { L, box, y0: rr.offsetHeight };
    // the empty blocks keep the full height, so scrolling works as if every row were there
    exDrawWindow(true, keep);
    b.scrollTop = keep;
    const one = box.children[1];
    if (one && one.offsetHeight && Math.abs(one.offsetHeight - EX.rowH) > 0.5) {
      EX.rowH = one.offsetHeight;
      exDrawWindow(true, keep);
      b.scrollTop = keep;
    }
    return;
  } else if (EX.panel === "changes") {
    if (MPath.is(EX.root) || !EX.root) {
      exNote(b, osT("Git changes are shown for folders on this PC."));
      return;
    }
    if (!EX.git) {
      exNote(b, "Checking…");
      return;
    }
    if (EX.git.noGit) {
      exNote(b, "Git is not installed, so changes cannot be shown. Install it, then close and reopen Chilli.");
      const g = document.createElement("button");
      g.className = "pill";
      g.style.margin = "6px 10px";
      g.textContent = "Get Git (git-scm.com)";
      g.onclick = () => window.open(osT("https://git-scm.com/downloads/win"), "_blank");
      b.appendChild(g);
      return;
    }
    if (EX.git.repos && EX.git.repos.length) {
      exProjects(b);
      b.scrollTop = keep;
      return;
    }
    if (EX.git.ask) {
      gitTrustAsk(b, EX.git.ask); // nothing ran, the user decides (git-trust.js)
      return;
    }
    if (!EX.git.ok) {
      exNote(b, exGitWhy(EX.git.why));
      return;
    }
    const h = mkRow("root");
    addIcon(h, "git");
    nm(h, EX.git.branch || "HEAD");
    h.appendChild(exHistory({ page: "log" }));
    h.lastChild.id = "gitHist";
    b.appendChild(h);
    exChanged(b, EX.git.items, EX.git.top || EX.root);
  } else {
    if (MPath.is(EX.root) || !EX.root) {
      exNote(b, osT("Finding files works for folders on this PC."));
      return;
    }
    const i = document.createElement("input");
    i.id = "fsq";
    i.placeholder = "Find files by name…";
    i.value = EX.q;
    i.spellcheck = false;
    b.appendChild(i);
    let tm;
    i.oninput = () => {
      EX.q = i.value;
      clearTimeout(tm);
      tm = setTimeout(() => {
        if (EX.q.trim().length < 2) {
          EX.res = null;
          exRender();
          return;
        }
        EX.sRid = EX.rid++;
        J({ t: "search", rid: EX.sRid, root: EX.root, q: EX.q.trim() });
      }, 220);
    };
    setTimeout(() => i.focus(), 0);
    if (EX.res) {
      if (!EX.res.length) exNote(b, "No files found");
      for (const it of EX.res) {
        const r = mkRow();
        if (it.d) addIcon(r, "folder");
        else fileBadge(r, it.p);
        nm(r, it.p);
        r.title = it.p;
        const full = joinP(EX.root, it.p);
        r.onclick = () => openFile(full);
        if (!it.d)
          r.oncontextmenu = e => {
            e.preventDefault();
            fileMenu(e, full);
          };
        atBtn(r, full);
        b.appendChild(r);
      }
    }
  }
}
function exNote(b, t) {
  const n = document.createElement("div");
  n.className = "note";
  n.textContent = t;
  b.appendChild(n);
}
