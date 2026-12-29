// The viewer on the right: its tabs, opening and showing a file, the header buttons, and the menu every file has.
"use strict";
const V = { path: "", rid: 0, libs: null, tabs: [], row: null, edit: new Set(), media: false };
// "Server: /path" for a file on a machine
const farShow = p => (window.Machines ? Machines.show(p) : p);
function openFile(path, line) {
  if (!path) return;
  if (!V.tabs.includes(path)) V.tabs.push(path);
  selectFile(path, line);
}
// the next picture takes the place of this one in its tab; a tab it already has is used instead
window.showInTab = (from, to) => {
  if (V.path !== from || from === to) return;
  const there = V.tabs.includes(to);
  V.tabs = V.tabs.filter(p => !there || p !== from).map(p => (p === from ? to : p));
  if (V.row) V.row = V.row.filter(p => !there || p !== from).map(p => (p === from ? to : p));
  V.path = to;
  V.line = 0;
  V.rid = EX.rid++;
  drawVTabs();
  J({ t: "read", rid: V.rid, path: to, edit: 0 }); // the old picture stays until this one is there
};
function drawVTabs() {
  const bar = $("#vtabs");
  if (tabDrag) return void (tabDrag.late = true); // a click or a drag would lose its tab: drawn when the button is up
  bar.textContent = "";
  if (V.tabs.length < 2 && !V.tabs.length) return;
  for (const p of V.tabs) {
    if (p === window.PVP) {
      previewTabs(bar);
      continue;
    }
    const d = document.createElement("div");
    d.tabPath = p;
    d.className = "vtab" + (p === V.path ? " on" : "");
    const label = ViewHdr.tabLabel(p, leaf);
    d.title = ViewHdr.isFileTab(p) ? farShow(p) : label;
    const n = document.createElement("span");
    n.textContent = label;
    const x = document.createElement("button");
    x.className = "vtx";
    x.textContent = "×";
    x.title = "Close tab (middle click also closes)";
    x.setAttribute("aria-label", "Close tab " + label);
    if (window.Edit && Edit.isDirty(p)) {
      d.classList.add("dirty");
      d.title = farShow(p) + " (unsaved changes)";
    }
    d.tabIndex = 0;
    if (p === V.path) d.setAttribute("aria-current", "true"); // not role="tab": that would hide the close button from screen readers
    d.append(n, x);
    d.onclick = e => {
      if (e.target === x) closeFile(p);
      else if (p !== V.path) selectFile(p);
    };
    d.onauxclick = e => {
      if (e.button === 1) {
        e.preventDefault();
        closeFile(p);
      }
    };
    d.onmousedown = e => {
      if (e.button === 1) e.preventDefault();
    };
    d.onkeydown = e => {
      if (e.target === d && (e.key === "Enter" || e.key === " ")) {
        e.preventDefault();
        if (p !== V.path) selectFile(p);
      }
    };
    d.oncontextmenu = e => {
      e.preventDefault();
      tabMenu(e, p);
    };
    bar.appendChild(d);
  }
  applyTabRow();
  const on = bar.querySelector(".on");
  on && on.scrollIntoView({ inline: "nearest" });
}
// unsaved changes: Save, Don't save or Cancel before a file or the whole viewer closes
function askUnsaved(paths, go) {
  paths = paths.filter(p => window.Edit && Edit.isDirty(p));
  if (!paths.length) return go();
  const names =
    paths.map(leaf).slice(0, 5).join(", ") + (paths.length > 5 ? " and " + (paths.length - 5) + " more" : "");
  choose(
    "Save changes?",
    (paths.length > 1 ? paths.length + " files have" : leaf(paths[0]) + " has") + " unsaved changes: " + names + ".",
    [
      ["Cancel", null],
      [
        "Don't save",
        "danger",
        () => {
          paths.forEach(p => {
            Edit.drop(p);
            V.edit.delete(p);
          });
          go();
        },
      ],
      [
        paths.length > 1 ? "Save all" : "Save",
        "go",
        async () => {
          for (const p of paths)
            if (!(await Edit.save(p))) {
              toast("Not saved: " + leaf(p));
              if (V.path !== p) selectFile(p);
              return;
            }
          go();
        },
      ],
    ],
  );
}
// which tabs a close closes is decided by ViewHdr.closePlan (viewhdr.js)
const isDirtyP = p => !!(window.Edit && Edit.isDirty(p));
function closeFile(path, ok) {
  const plan = ViewHdr.closePlan(V.tabs, V.path, "one", path, isDirtyP);
  if (!ok && plan.dirty.length) return askUnsaved(plan.dirty, () => closeFile(path, true));
  V.edit.delete(path);
  if (!plan.close.length) return;
  V.tabs = plan.tabs;
  if (plan.closeViewer) return closeView(true);
  if (plan.next !== V.path) MPath.quiet(() => selectFile(plan.next));
  else drawVTabs();
}
function closeOtherTabs(path, ok) {
  const plan = ViewHdr.closePlan(V.tabs, V.path, "others", path, isDirtyP);
  if (!ok && plan.dirty.length) return askUnsaved(plan.dirty, () => closeOtherTabs(path, true));
  plan.close.forEach(p => V.edit.delete(p));
  V.tabs = plan.tabs;
  if (plan.next !== V.path) MPath.quiet(() => selectFile(plan.next));
  else drawVTabs();
}
// right click on a tab: closing first, then the menu of the file
function tabMenu(e, p, close) {
  const m = $("#menu");
  if (ViewHdr.isFileTab(p)) fileMenu(e, p);
  else {
    m.textContent = "";
    m.style.bottom = "";
  }
  const first = m.firstChild,
    item = (l, fn) => {
      const d = document.createElement("div");
      d.textContent = l;
      d.onclick = () => {
        m.classList.remove("on");
        fn();
      };
      m.insertBefore(d, first);
      return d;
    };
  item("Close tab", close || (() => closeFile(p)));
  item("Close other tabs", () => closeOtherTabs(p));
  item("Close all tabs", () => closeView());
  if (first) {
    const s = document.createElement("div");
    s.className = "msep";
    m.insertBefore(s, first);
  }
  m.classList.add("on");
  m.style.left = Math.max(4, Math.min(e.clientX, innerWidth - m.offsetWidth - 4)) + "px";
  m.style.top = Math.max(4, Math.min(e.clientY, innerHeight - m.offsetHeight - 4)) + "px";
}
// Ctrl+W closes a tab only while the viewer has the keyboard: in a terminal it deletes a word
$("#view").addEventListener("keydown", e => {
  if (Os.mod(e) && !e.shiftKey && !e.altKey && e.key.toLowerCase() === "w" && V.path && !$("#cfm")) {
    e.preventDefault();
    e.stopPropagation();
    closeFile(V.path);
  }
});
// ---------------- another order of the tabs: drag one, or Ctrl+Shift+Left and Right on it ----------------
// Pages of the preview and files mix freely. V.row is the order after a move: the paths, and "p" + number for a page.
let tabDrag = null; // {d, x, grab, id, on}
const tabKey = c => (c.pvTab ? "p" + c.pvTab : c.tabPath);
const tabsInRow = () => [...$("#vtabs").children].filter(c => c.classList.contains("vtab"));
// the + of the preview follows its last page
function placeTabAdd() {
  const add = $("#vtabs .vtadd"),
    pages = tabsInRow().filter(c => c.tabPath === window.PVP);
  if (add && pages.length) pages[pages.length - 1].after(add);
}
// Puts the tabs into the order the user made. A new one comes after the tab it was opened from.
function applyTabRow() {
  if (!V.row) return;
  const all = tabsInRow(),
    by = new Map(all.map(c => [tabKey(c), c])),
    row = V.row.filter(k => by.has(k));
  let before = null;
  for (const c of all) {
    const k = tabKey(c);
    if (!row.includes(k)) row.splice(before === null ? 0 : row.indexOf(before) + 1, 0, k);
    before = k;
  }
  V.row = row;
  $("#vtabs").append(...row.map(k => by.get(k)));
  placeTabAdd();
}
function shiftTab(d, dir) {
  const row = tabsInRow(),
    to = row[row.indexOf(d) + dir];
  if (!to) return false;
  if (dir > 0) to.after(d);
  else to.before(d);
  placeTabAdd();
  return true;
}
function keepTabOrder() {
  const all = tabsInRow();
  V.row = all.map(tabKey);
  V.tabs = [...new Set(all.map(c => c.tabPath))];
  if (window.Preview) Preview.orderTabs(all.filter(c => c.pvTab).map(c => c.pvTab));
}
function endTabDrag(keep) {
  const g = tabDrag;
  if (!g) return;
  g.d.style.transform = "";
  if (g.on && keep) keepTabOrder();
  tabDrag = null;
  if (g.on) drawVTabs();
  else if (g.late) setTimeout(drawVTabs, 0); // after the click
}
$("#vtabs").addEventListener("pointerdown", e => {
  const d = e.target.closest(".vtab");
  if (e.button || !d || e.target.closest(".vtx")) return;
  tabDrag = { d, x: e.clientX, grab: e.clientX - d.getBoundingClientRect().left, id: e.pointerId, on: false };
});
// the browser's own drag of a picture or a text would end ours
$("#vtabs").addEventListener("dragstart", e => e.preventDefault());
// on the window: a fast pointer has left the row before the drag begins
addEventListener("pointermove", e => {
  const g = tabDrag;
  if (!g || e.pointerId !== g.id) return;
  if (!e.buttons) return endTabDrag(false); // the button went up outside the window
  if (!g.on) {
    if (Math.abs(e.clientX - g.x) < 6) return;
    g.on = true;
    g.d.classList.add("drag");
    $("#vtabs").setPointerCapture(g.id); // also over the page of the preview; and the click that follows is not one on a tab
  }
  const bar = $("#vtabs"),
    edge = bar.getBoundingClientRect(),
    left = e.clientX - g.grab;
  g.d.style.transform = "";
  const wide = g.d.getBoundingClientRect().width;
  // a row that is longer than its place moves along
  if (e.clientX < edge.left + 24) bar.scrollLeft -= 12;
  else if (e.clientX > edge.right - 24) bar.scrollLeft += 12;
  for (let n = tabsInRow().length; n > 0; n--) {
    const row = tabsInRow(),
      i = row.indexOf(g.d),
      mid = c => {
        const r = c.getBoundingClientRect();
        return r.left + r.width / 2;
      };
    if (row[i + 1] && left + wide > mid(row[i + 1])) shiftTab(g.d, 1);
    else if (row[i - 1] && left < mid(row[i - 1])) shiftTab(g.d, -1);
    else break;
  }
  // the tab stays under the pointer, inside the row
  const now = g.d.getBoundingClientRect().left,
    want = Math.max(edge.left, Math.min(left, edge.right - wide));
  g.d.style.transform = "translateX(" + (want - now) / (g.d.currentCSSZoom || 1) + "px)";
});
addEventListener("pointerup", () => endTabDrag(true));
addEventListener("pointercancel", () => endTabDrag(false));
$("#vtabs").addEventListener("keydown", e => {
  const d = e.target;
  if (!d.tabPath || !Os.mod(e) || !e.shiftKey || e.altKey || (e.key !== "ArrowLeft" && e.key !== "ArrowRight")) return;
  e.preventDefault();
  e.stopPropagation();
  if (!shiftTab(d, e.key === "ArrowRight" ? 1 : -1)) return;
  keepTabOrder();
  d.scrollIntoView({ block: "nearest", inline: "nearest" });
  d.focus();
});
// Escape puts a dragged tab back
addEventListener(
  "keydown",
  e => {
    if (e.key !== "Escape" || !tabDrag || !tabDrag.on) return;
    e.preventDefault();
    e.stopPropagation();
    endTabDrag(false);
  },
  true,
);
// the tab strip has no scrollbar: the wheel moves it sideways
$("#vtabs").addEventListener(
  "wheel",
  e => {
    const b = e.currentTarget;
    if (b.scrollWidth > b.clientWidth && Math.abs(e.deltaY) > Math.abs(e.deltaX)) {
      b.scrollLeft += e.deltaY;
      e.preventDefault();
    }
  },
  { passive: false },
);
// keepMedia: the program has just prepared a video or PDF for the file that is about to be shown
function leaveView(keepMedia) {
  if (window.Edit) Edit.unmount();
  if (window.Gallery && !keepMedia) Gallery.close();
  if (V.media && !keepMedia) {
    V.media = false;
    J({ t: "unmedia" });
  }
  const b = $("#vb");
  b.classList.remove("full", "editing");
  b.style.overflow = "";
  $("#vEdit").classList.remove("on");
}
const editing = p => V.edit.has(p) || !!(window.Edit && Edit.isDirty(p));
function selectFile(path, line) {
  leaveView();
  V.line = line || 0;
  V.path = path;
  V.rid = EX.rid++;
  drawVTabs();
  const v = $("#view");
  v.classList.add("on");
  if (NARROW()) {
    showSide = false;
    showExp = false;
    applyLayout();
  } else fitView();
  applyHeader(null);
  const b = $("#vb");
  b.textContent = "";
  const n = document.createElement("div");
  n.className = "vn";
  n.textContent = "Loading…";
  b.appendChild(n);
  // our own pages are never asked for as a file
  if (path === CHATP) {
    startChat();
    requestAnimationFrame(fitAll);
    return;
  }
  if (window.ACTP && path === window.ACTP) {
    window.showActivity();
    requestAnimationFrame(fitAll);
    return;
  }
  if (window.GITP && path === window.GITP) {
    window.showGit();
    requestAnimationFrame(fitAll);
    return;
  }
  if (window.PVP && path === window.PVP) {
    window.showPreview();
    requestAnimationFrame(fitAll);
    return;
  }
  J({ t: "read", rid: V.rid, path, edit: editing(path) ? 1 : 0 });
  requestAnimationFrame(fitAll);
}
const VIEW_MIN = 280,
  TERM_MIN = 300; // what a dragged viewer leaves of the terminal
const viewEnd = () => $("#view").getBoundingClientRect().right;
const viewWidth = px =>
  Math.round(Math.max(VIEW_MIN, Math.min(px, viewEnd() - termsEl.getBoundingClientRect().left - TERM_MIN)));
// the room changed: a chosen width is cut to it, and comes back when there is room again
window.refitView = () => {
  if (!NARROW() && $("#view").classList.contains("on") && panelSize.get("vw")) fitView();
};
function fitView() {
  // a width the user chose stays, whatever is opened
  const own = panelSize.get("vw");
  if (own) {
    document.documentElement.style.setProperty("--vw", viewWidth(own) + "px");
    requestAnimationFrame(fitAll);
    return;
  }
  // the terminal keeps at least 480 px: the viewer gets narrower first, then the sessions panel goes away
  const wd = q => $(q).getBoundingClientRect().width,
    pw = () => (showSide ? wd("#side") : 0) + (showExp ? wd("#exp") : 0); // measured, because they can be dragged
  let vw = Math.min(innerWidth * 0.46, innerWidth - pw() - 480);
  if (vw < 320 && showSide) {
    showSide = false;
    store.set("side", false);
    applyLayout();
    vw = Math.min(innerWidth * 0.46, innerWidth - pw() - 480);
  }
  document.documentElement.style.setProperty("--vw", Math.max(300, vw) + "px");
  requestAnimationFrame(fitAll);
}
function restoreView(t) {
  const vs = t.vs || { path: "", tabs: [] };
  if (!vs.tabs.length) {
    if ($("#view").classList.contains("on")) closeView(true, true);
    return;
  }
  V.tabs = vs.tabs.slice();
  V.row = vs.row || null;
  if (vs.edit) V.edit.add(vs.path); // an agent opened it for editing meanwhile
  MPath.quiet(() => selectFile(vs.path && vs.tabs.includes(vs.path) ? vs.path : V.tabs[V.tabs.length - 1], vs.line));
}
// ok = already asked. hide = another session comes to the front: each has its own tabs, and unsaved text stays.
function closeView(ok, hide) {
  if (!ok && !hide && window.Edit) return askUnsaved(V.tabs.slice(), () => closeView(true));
  leaveView();
  if (!hide) V.tabs.forEach(p => V.edit.delete(p));
  $("#view").classList.remove("on");
  V.path = "";
  V.tabs = [];
  V.row = null;
  $("#vtabs").textContent = "";
  requestAnimationFrame(() => {
    fitAll();
    active && termFocus();
  });
}
const LANG = {
  js: "javascript",
  mjs: "javascript",
  cjs: "javascript",
  jsx: "javascript",
  ts: "typescript",
  tsx: "typescript",
  json: "json",
  jsonc: "json",
  css: "css",
  scss: "scss",
  less: "less",
  html: "xml",
  htm: "xml",
  xml: "xml",
  svg: "xml",
  vue: "xml",
  py: "python",
  cs: "csharp",
  java: "java",
  go: "go",
  rs: "rust",
  sh: "bash",
  bash: "bash",
  zsh: "bash",
  ps1: "powershell",
  psm1: "powershell",
  sql: "sql",
  yml: "yaml",
  yaml: "yaml",
  toml: "ini",
  ini: "ini",
  env: "ini",
  md: "markdown",
  php: "php",
  rb: "ruby",
  c: "c",
  h: "c",
  cpp: "cpp",
  hpp: "cpp",
  cc: "cpp",
  swift: "swift",
  kt: "kotlin",
  dockerfile: "dockerfile",
  diff: "diff",
  patch: "diff",
  bat: "dos",
  cmd: "dos",
  graphql: "graphql",
  lua: "lua",
  r: "r",
  csproj: "xml",
  prisma: "graphql",
};
let hlReady = null;
const hlLib = () => hlReady || (hlReady = loadScript("lib/hljs.js"));
const langOf = p => {
  const f = leaf(p).toLowerCase();
  return LANG[f] || LANG[f.split(".").pop() || ""] || (f === "dockerfile" ? "dockerfile" : null);
};
async function mdLibs() {
  if (!V.libs) V.libs = Promise.all([loadScript("lib/marked.js"), loadScript("lib/purify.js")]);
  await V.libs;
}
function partBanner(o) {
  const b = $("#vb"),
    n = document.createElement("div");
  n.className = "vn";
  n.style.cssText =
    "position:sticky;top:0;z-index:2;display:flex;gap:10px;align-items:center;justify-content:space-between";
  const m = document.createElement("span");
  m.textContent =
    "Large file (" +
    (o.size / 1048576).toFixed(1) +
    " MB): showing the " +
    (o.part === "tail" ? "last" : "first") +
    " 1 MB.";
  const bt = document.createElement("button");
  bt.className = "pill";
  bt.textContent = o.part === "tail" ? "Show the start" : "Show the end";
  bt.onclick = () => {
    V.rid = EX.rid++;
    J({ t: "read", rid: V.rid, path: o.path, tail: o.part === "tail" ? 0 : 1 });
  };
  n.append(m, bt);
  b.prepend(n);
}
let showTok = 0;
// the editor and the viewers for tables, PDF, archives and so on load when they are first needed
let edReady = null,
  vwReady = null;
const edLib = () =>
  edReady ||
  (edReady = loadScript("editmodel.js")
    .then(() => loadScript("editor.js"))
    .catch(e => {
      edReady = null;
      throw e;
    }));
const vwLib = () =>
  vwReady ||
  (vwReady = loadScript("views.js").catch(e => {
    vwReady = null;
    throw e;
  }));
let galReady = null;
const galLib = () =>
  galReady ||
  (galReady = loadScript("gallery.js").catch(e => {
    galReady = null;
    throw e;
  }));
const NEEDS_VIEWS = /\.(csv|tsv|tab|json)$/i;
// a "%" that belongs to the name ("100%.md") is no code
const decodeLink = s => {
  try {
    return decodeURI(s);
  } catch (e) {
    return s;
  }
};
async function showFile(o) {
  const my = ++showTok,
    b = $("#vb");
  leaveView(true);
  b.textContent = "";
  b.scrollTop = 0;
  const note = t => {
    const n = document.createElement("div");
    n.className = "vn";
    n.textContent = t;
    b.appendChild(n);
  };
  applyHeader(o);
  if (window.Gallery && o.kind !== "img") Gallery.close();
  V.media = !!o.url;
  // opening it would connect to the machine, so only on a click
  if (o.kind === "err" && o.code === "ask") return Machines.askCard(b, o);
  if (o.kind === "err" && o.code === "missing") return missingCard(b, o);
  if (o.kind === "err") return note("Cannot open: " + o.error);
  const scriptNote = () => {
    if (!MPath.is(o.path) && o.kind === "text" && (o.risky || isScriptPath(o.path))) {
      const n = document.createElement("div");
      n.className = "vn script";
      n.textContent = SCRIPT_NOTE;
      b.prepend(n);
    }
  };
  if (editing(o.path)) {
    if (o.kind === "text" && o.editable && !o.part) {
      try {
        await edLib();
        if (langOf(o.path) && o.text.length < 150000) await hlLib().catch(() => {});
      } catch (e) {
        return note("The editor could not load: " + e);
      }
      if (my !== showTok) return;
      V.edit.add(o.path);
      applyHeader(o, true);
      Edit.mount(b, { ...o, line: V.line });
      scriptNote();
      return;
    }
    V.edit.delete(o.path);
    toast(o.why || (o.part ? "Files over 2 MB open read-only." : "This file cannot be edited here."));
  }
  if (o.why && o.kind === "text" && !o.part) {
    const n = document.createElement("div");
    n.className = "vn";
    n.textContent = o.why;
    b.appendChild(n);
  }
  scriptNote();
  // nothing from a machine is opened with a program of this computer
  if (MPath.is(o.path) && (o.kind === "big" || o.kind === "bin")) return Machines.binCard(b, o);
  if (o.kind === "big")
    return note(
      "File is large (" + (o.size / 1048576).toFixed(1) + " MB). Use the buttons above to open it with another app.",
    );
  if (o.kind === "img") {
    try {
      await galLib();
    } catch (e) {
      return note("Cannot show this picture: " + e);
    }
    if (my === showTok) Gallery.show(b, o);
    return;
  }
  if (o.kind !== "text" || (!o.raw && !o.part && NEEDS_VIEWS.test(o.path))) {
    try {
      await vwLib();
    } catch (e) {
      return note("Cannot show this file: " + e);
    }
    if (my !== showTok) return;
    if (ChilliViews.show(b, o)) return;
    b.textContent = "";
  }
  if (/\.(md|markdown)$/i.test(o.path)) {
    try {
      await mdLibs();
      if (my !== showTok) return;
      const html = DOMPurify.sanitize(marked.parse(o.text.replace(/^---\r?\n[\s\S]*?\r?\n---\r?\n/, "")), {
        ADD_ATTR: ["target"],
        FORBID_TAGS: [
          "style",
          "form",
          "input",
          "button",
          "label", // it would press any button of Chilli that it names
          "textarea",
          "iframe",
          "object",
          "embed",
          "map",
          "area",
        ].concat(MPath.is(o.path) ? ["svg"] : []),
        FORBID_ATTR: ["style"].concat(MPath.is(o.path) ? ["id", "name"] : []),
      });
      const d = document.createElement("div");
      d.className = "md-body";
      d.innerHTML = html; // cleaned by DOMPurify
      // a file of a machine cannot borrow the look of our dialogs
      if (MPath.is(o.path))
        d.querySelectorAll("[class]").forEach(e => {
          const l = /(?:^|\s)(language-[\w+-]+)/.exec(e.className);
          e.className = l ? l[1] : "";
        });
      d.querySelectorAll("a").forEach(a => {
        const h = a.getAttribute("href") || "";
        if (/^https?:|^mailto:/i.test(h)) {
          a.target = "_blank";
          a.title = linkTip(h);
        } else if (h && !h.startsWith("#")) {
          const clean = decodeLink(h.split("#")[0]);
          a.onclick = e => {
            e.preventDefault();
            if (MPath.is(o.path)) return openFile(MPath.link(o.path, clean));
            openFile(normPath(joinP(dirOf(o.path), clean.replace(/\//g, "\\"))));
          };
        } else if (h.startsWith("#")) {
          a.onclick = e => {
            e.preventDefault();
            const target = [...d.querySelectorAll("[id]")].find(x => x.id === h.slice(1));
            if (target) target.scrollIntoView();
          };
        } else a.onclick = e => e.preventDefault(); // an empty link would load Chilli again
      });
      d.querySelectorAll("img").forEach(i => {
        const src = i.getAttribute("src") || "";
        if (src && !/^(https?:|data:)/i.test(src)) i.remove();
      });
      try {
        await hlLib();
        if (my !== showTok) return;
        d.querySelectorAll("pre code").forEach(cb => {
          const m = /language-([\w+-]+)/.exec(cb.className),
            l = m && (LANG[m[1]] || m[1]);
          if (l && hljs.getLanguage(l))
            cb.innerHTML = hljs.highlight(cb.textContent, { language: l, ignoreIllegals: true }).value;
        });
      } catch (e) {
        // the code is shown without colours
      }
      if (my !== showTok) return;
      linkLocals(d);
      b.appendChild(d);
      return;
    } catch (e) {
      // cannot be shown as Markdown: the text is shown below
    }
  }
  const pre = document.createElement("pre");
  pre.className = "src";
  const lines = o.text.split("\n").length,
    g = document.createElement("div");
  g.className = "gut";
  g.textContent = Array.from({ length: lines }, (_, i) => i + 1).join("\n");
  const c = document.createElement("code");
  c.className = "code";
  c.textContent = o.text;
  const lang = langOf(o.path);
  if (lang && o.text.length < 150000) {
    try {
      await hlLib();
      if (hljs.getLanguage(lang)) {
        const r = hljs.highlight(o.text, { language: lang, ignoreIllegals: true });
        c.innerHTML = r.value;
      }
    } catch (e) {
      // shown without colours
    }
  }
  linkLocals(c);
  pre.append(g, c);
  b.appendChild(pre);
  if (V.line) b.scrollTop = Math.max(0, (V.line - 4) * 19.4);
}
// A folder is shown in the explorer, whoever asked to open it. A path that is missing gets a card that says so.
function dropViewerTab(p) {
  V.edit.delete(p);
  V.tabs = V.tabs.filter(x => x !== p);
  if (V.tabs.length) MPath.quiet(() => selectFile(V.tabs[V.tabs.length - 1]));
  else closeView(true);
}
function folderFromViewer(p) {
  dropViewerTab(p);
  openFolder(p);
}
function missingCard(b, o) {
  const p = o.path,
    c = document.createElement("div");
  c.className = "vmiss";
  c.style.cssText =
    "margin:24px 4px;padding:16px;border:1px solid var(--line2);border-radius:10px;background:var(--bg);max-width:560px";
  const h = document.createElement("b");
  h.textContent = "Not found";
  h.style.cssText = "display:block;font-size:14px;margin-bottom:6px";
  const pp = document.createElement("code");
  pp.textContent = farShow(p);
  pp.style.cssText = "display:block;word-break:break-all;color:var(--muted);font-size:12px;margin-bottom:12px";
  const row = document.createElement("div");
  row.style.cssText = "display:flex;gap:8px;flex-wrap:wrap";
  const cp = document.createElement("button");
  cp.className = "pill";
  cp.textContent = "Copy path";
  cp.onclick = () => {
    navigator.clipboard.writeText(p);
    toast("Copied", "ok");
  };
  row.appendChild(cp);
  if (o.parent) {
    const up = document.createElement("button");
    up.className = "pill go";
    up.textContent = "Open parent folder";
    up.onclick = () => {
      const d = dirOf(p);
      dropViewerTab(p);
      openFolder(/^[A-Za-z]:$/.test(d) ? d + "\\" : d);
    };
    row.appendChild(up);
  }
  c.append(h, pp, row);
  b.appendChild(c);
}
// The only place that shows and hides the header buttons, by the rules in viewhdr.js.
// o = the program's answer for V.path (null while loading and for our own pages), edOn = the editor is open.
function applyHeader(o, edOn) {
  const p = V.path,
    mode = ViewHdr.classify(p, o || null, !!edOn);
  V.mode = mode;
  const a = ViewHdr.actionsFor(mode, !!(o && (o.risky || isScriptPath(o.path || p))));
  for (const [id, k] of [
    ["#vEdit", "edit"],
    ["#vExt", "ext"],
    ["#vMore", "more"],
    ["#vX", "close"],
  ]) {
    const b = $(id);
    b.hidden = !a[k] || (k === "ext" && MPath.is(p));
    b.title = a.tips[k];
    b.setAttribute("aria-label", a.tips[k].replace(/ \(.*\)$/, ""));
  }
  $("#vEdit").classList.toggle("on", a.editOn);
  $("#vEdit").setAttribute("aria-pressed", a.editOn ? "true" : "false");
  const t = ViewHdr.titleFor(mode, p, leaf, x => farShow(dirOf(x))),
    vt = $("#vt");
  vt.textContent = t.main;
  if (t.sub) {
    const sm = document.createElement("small");
    sm.textContent = t.sub;
    vt.appendChild(sm);
  }
  vt.title = farShow(t.tip);
}
window.applyHeader = applyHeader;
applyHeader(null);
// the header buttons only ever act on a real file
const fileNow = () => V.path && ViewHdr.isFileTab(V.path) && V.mode !== "error";
$("#vX").onclick = () => closeView();
$("#vExt").onclick = () => fileNow() && J({ t: "openPath", path: V.path, cwd: EX.root });
$("#vEdit").onclick = () => {
  const p = V.path;
  if (!fileNow()) return;
  if (V.edit.has(p)) stopEditing(p);
  else editFile(p);
};
$("#vMore").onclick = e => {
  if (fileNow()) {
    e.stopPropagation();
    const r = e.currentTarget.getBoundingClientRect();
    fileMenu({ clientX: r.left, clientY: r.bottom + 4 }, V.path);
  }
};
function editFile(path, line) {
  if (!isPlainFilePath(path) && !MPath.is(path)) return toast(osT("Only plain files on a local drive can be edited"));
  V.edit.add(path);
  openFile(path, line);
}
// "Done" in the editor: back to reading, after asking about unsaved changes
window.stopEditing = function (p) {
  const go = () => {
    V.edit.delete(p);
    if (V.path === p) selectFile(p);
  };
  if (window.Edit && Edit.isDirty(p)) askUnsaved([p], go);
  else go();
};
window.showRaw = function (o) {
  if (o.path === V.path) showFile({ ...o, raw: true });
};
window.editFile = editFile;
// the menu of a file, the same wherever a file is shown
function fileMenu(e, path, extra) {
  if (MPath.is(path)) return Machines.rowMenu(e, path);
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
  const sep = () => {
    const s = document.createElement("div");
    s.className = "msep";
    m.appendChild(s);
  };
  add("Open in viewer", () => {
    V.edit.delete(path);
    openFile(path);
  });
  add("Edit in Chilli", () => editFile(path));
  add("Open in external editor", () => J({ t: "openWith", mode: "external", path }));
  add(defaultAppLabel(path), () => J({ t: "openWith", mode: "default", path }));
  sep();
  if (extra) extra(add);
  add("Add path to session", () => {
    if (active) {
      active.term.paste(Os.quote(path) + " ");
      termFocus();
    }
  });
  add("Copy path", () => {
    navigator.clipboard.writeText(path);
    toast("Path copied", "ok");
  });
  add(osT("Show in Windows Explorer"), () => J({ t: "openWith", mode: "reveal", path }));
  m.style.bottom = "";
  m.style.left = Math.max(4, Math.min(e.clientX, innerWidth - 240)) + "px";
  m.style.top = Math.max(4, Math.min(e.clientY, innerHeight - (extra ? 330 : 270))) + "px";
  m.classList.add("on");
}
window.fileMenu = fileMenu;
(() => {
  const g = $("#vgrip");
  let drag = false,
    width = 0;
  g.addEventListener("mousedown", e => {
    drag = true;
    width = 0;
    e.preventDefault();
    document.body.style.userSelect = "none";
  });
  addEventListener("mousemove", e => {
    if (!drag) return;
    width = viewWidth(viewEnd() - e.clientX);
    document.documentElement.style.setProperty("--vw", width + "px");
  });
  addEventListener("mouseup", () => {
    if (drag) {
      drag = false;
      document.body.style.userSelect = "";
      if (width) panelSize.set("vw", width);
      fitAll();
    }
  });
  g.addEventListener("dblclick", () => {
    panelSize.set("vw", 0);
    fitView();
  });
})();

const CHATP = "chat:view";
$("#cChat").onclick = () => openFile(CHATP);
