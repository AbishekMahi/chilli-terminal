// Workspaces (saved sets of tabs, groups and split layouts, encrypted by the window: app\Snapshots.cs) and layout templates.
// Restoring opens tabs in their folders; Claude tabs resume their conversation only after you confirm; no saved command is
// ever run (none is stored). Everything shown comes from the file through textContent. User guide: docs/WORKSPACES.md.
(function () {
  "use strict";
  const B = window.PageExtras,
    el = B.el;
  const ANSWER_MS = 60000; // encrypting with a passphrase takes a moment
  const PASSPHRASE_MIN = 10;
  const TEMPLATES_MAX = 20;
  let rid = 1;
  const waits = {};
  function call(op, args) {
    return new Promise(res => {
      const r = rid++;
      waits[r] = res;
      J(Object.assign({ t: "ws", op, rid: r }, args || {}));
      setTimeout(() => {
        if (waits[r]) {
          delete waits[r];
          res({ ok: false, error: "no answer from the window" });
        }
      }, ANSWER_MS);
    });
  }
  B.routes.ws = o => {
    const w = waits[o.rid];
    if (w) {
      delete waits[o.rid];
      w(o);
    }
  };

  /* ---------- capture the current window ---------- */
  function capture() {
    const list = tabs.filter(t => !t.ended && !t.machine);
    const ix = new Map(list.map((t, i) => [t.id, i + 1]));
    const groups = store.get("groups", {}) || {};
    const out = {
      tabs: list.map(t => ({
        id: t.id,
        kind: t.kind,
        cwd: t.cwd || "",
        name: t.custom ? t.name : "",
        hard: !!t.custom,
        group: groups[t.id] || "",
      })),
      panes: [],
    };
    // a pane tree with session ids -> the same with places in the list; null when a session of it is not saved
    const remap = n => {
      if (typeof n === "number") return ix.has(n) ? ix.get(n) : null;
      if (!n || typeof n !== "object" || !Array.isArray(n.c)) return null;
      const c = n.c.map(remap);
      return c.some(x => x === null) ? null : { d: n.d, r: n.r, c };
    };
    for (const t of list) {
      const s = window.panesFor ? panesFor(t) : undefined;
      if (!s) continue;
      const r = remap(s);
      if (r) out.panes.push(r);
    }
    if (active && ix.has(active.id)) out.active = ix.get(active.id);
    const p = store.get("prefs", {}) || {};
    const z = {};
    if (p.font && p.font.size) z.font = p.font.size;
    if (p.pz) z.pz = p.pz;
    if (Object.keys(z).length) out.zoom = z;
    if (CFG.tabs && CFG.tabs.position) out.strip = CFG.tabs.position;
    return out;
  }

  /* ---------- open tabs from a workspace or a template ---------- */
  function openSet(data, opts) {
    opts = opts || {};
    const made = [];
    for (const s of data.tabs || []) {
      const kind = s.kind === "claude" ? "claude" : "shell";
      const cwd = opts.cwd !== undefined ? opts.cwd : isLocalDrivePath(s.cwd || "") ? s.cwd : "";
      const resume =
        kind === "claude" &&
        opts.resume &&
        /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(s.sid || "");
      const t = newTab(kind, {
        cwd,
        name: cleanText(s.name || "", 256),
        hard: !!s.hard && !!s.name,
        args: resume ? "--resume " + s.sid : "",
        background: true,
      });
      made.push(t);
      if (s.group && window.groupSession)
        try {
          groupSession(t, cleanText(s.group, 64));
        } catch (e) {}
    }
    const remap = n => {
      if (typeof n === "number") return made[n - 1] ? made[n - 1].id : null;
      return n && Array.isArray(n.c) ? { d: n.d, r: n.r, c: n.c.map(remap) } : null;
    };
    const ok = n => typeof n === "number" || (n && Array.isArray(n.c) && n.c.every(ok));
    const trees = (data.panes || []).map(remap).filter(ok);
    if (trees.length && window.withPanes)
      setTimeout(() => withPanes(P => P.restore(trees.map(p => ({ panes: p })))), 300);
    if (opts.view) {
      if (data.zoom && window.setPrefExt) {
        if (data.zoom.font) setPrefExt("font.size", data.zoom.font);
        if (data.zoom.pz) setPrefExt("pz", data.zoom.pz);
      }
      if (data.strip && window.setTabPosition) setTabPosition(data.strip);
    }
    const a = made[(data.active || 1) - 1] || made[0];
    if (a) setTimeout(() => activate(a), trees.length ? 450 : 50);
    return made;
  }

  /* ---------- templates ---------- */
  const BUILTIN = [
    { name: "Dev: 3 sessions", tabs: [{ kind: "shell" }, { kind: "shell" }, { kind: "shell" }], panes: [] },
    {
      name: "Claude + shell split",
      tabs: [{ kind: "claude" }, { kind: "shell" }],
      panes: [{ d: "h", r: [0.5, 0.5], c: [1, 2] }],
    },
    {
      name: "2x2 grid",
      tabs: [{ kind: "shell" }, { kind: "shell" }, { kind: "shell" }, { kind: "shell" }],
      panes: [
        {
          d: "v",
          r: [0.5, 0.5],
          c: [
            { d: "h", r: [0.5, 0.5], c: [1, 2] },
            { d: "h", r: [0.5, 0.5], c: [3, 4] },
          ],
        },
      ],
    },
  ];
  const userT = () => {
    const v = store.get("wsTemplates", []);
    return Array.isArray(v) ? v.filter(x => x && Array.isArray(x.tabs)).slice(0, TEMPLATES_MAX) : [];
  };
  function openTemplate(tp) {
    const cwd = active && isLocalDrivePath(active.cwd || "") ? active.cwd : "";
    openSet(
      { tabs: tp.tabs.map(x => ({ kind: x.kind === "claude" ? "claude" : "shell" })), panes: tp.panes || [] },
      { cwd },
    );
    toast("Opened layout: " + tp.name);
  }
  function saveTemplate(name) {
    const c = capture();
    // kinds and layout only: no folders, names or conversation ids
    const t = { name: cleanText(name || "My layout", 60), tabs: c.tabs.map(x => ({ kind: x.kind })), panes: c.panes };
    const l = userT();
    l.push(t);
    store.set("wsTemplates", l.slice(-TEMPLATES_MAX));
    toast("Saved layout: " + t.name);
  }
  B.templates = { BUILTIN, openTemplate, saveTemplate, userT };

  /* ---------- dialog ---------- */
  let dlg = null;
  function close() {
    if (!dlg) return;
    dlg.remove();
    dlg = null;
    document.removeEventListener("keydown", esc, true);
    if (active) termFocus();
  }
  function esc(e) {
    if (e.key === "Escape" && dlg) {
      e.stopPropagation();
      e.preventDefault();
      close();
    }
  }
  function shell(title) {
    close();
    dlg = el("div", "b5dlg");
    dlg.setAttribute("role", "dialog");
    dlg.setAttribute("aria-modal", "true");
    dlg.setAttribute("aria-label", title);
    const box = el("div", "box");
    const head = el("div", "head");
    head.append(el("h2", "", title));
    const x = el("button", "pill", "Close");
    x.onclick = close;
    head.append(x);
    box.append(head);
    dlg.append(box);
    dlg.onmousedown = e => {
      if (e.target === dlg) close();
    };
    document.body.append(dlg);
    document.addEventListener("keydown", esc, true);
    return box;
  }
  const btn = (t, cls, fn) => {
    const b = el("button", "pill" + (cls ? " " + cls : ""), t);
    b.type = "button";
    b.onclick = fn;
    return b;
  };
  const input = (type, ph) => {
    const i = document.createElement("input");
    i.type = type;
    i.placeholder = ph || "";
    i.spellcheck = false;
    i.autocomplete = "off";
    i.onkeydown = e => e.stopPropagation();
    return i;
  };
  const when = s => {
    const d = new Date(s);
    return isNaN(d) ? "" : d.toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });
  };

  function confirmResume(data) {
    const sess = (data.tabs || []).filter(t => t.kind === "claude" && t.sid);
    if (!sess.length) return Promise.resolve(false);
    return new Promise(res => {
      const box = shell("Resume Claude conversations?");
      box.append(
        el(
          "p",
          "note",
          "This workspace has " +
            sess.length +
            " Claude session" +
            (sess.length > 1 ? "s" : "") +
            " that can continue where they left off (claude --resume). Only resume workspaces you saved yourself.",
        ),
      );
      for (const s of sess.slice(0, 12)) {
        const r = el("div", "rowx");
        const g = el("div", "grow");
        g.append(el("b", "", s.name || "Claude session"), el("small", "", s.cwd || "home folder"));
        r.append(g);
        box.append(r);
      }
      const row = el("div", "rowx");
      row.append(
        btn("Resume conversations", "pri", () => {
          close();
          res(true);
        }),
        btn("Start fresh Claude sessions", "", () => {
          close();
          res(false);
        }),
        btn("Cancel", "", () => {
          close();
          res(null);
        }),
      );
      box.append(row);
    });
  }

  async function openWorkspace(it, pass) {
    const r = await call("open", { id: it.id, pass: pass || undefined });
    if (!r.ok) return r;
    const resume = await confirmResume(r.data);
    if (resume === null) return { ok: true, cancelled: true };
    openSet(r.data, { resume, view: true });
    toast("Opened workspace: " + r.name);
    return r;
  }

  // the list lives on Settings > Workspaces; panel() shows the same content in a dialog (used by scripts)
  function panel() {
    const nm = fill(shell("Workspaces"), close);
    setTimeout(() => nm.focus(), 0);
  }
  function fill(box, done) {
    box.append(
      el(
        "p",
        "note",
        osT(
          "Save the sessions you have open (folders, names, groups, split layout, text size and tab strip) and open them again later. Files are encrypted: by your Windows account, or with a passphrase you choose.",
        ),
      ),
    );
    // save form
    box.append(el("h3", "", "Save the current sessions"));
    const nm = input("text", "Name, e.g. Release work");
    nm.value = "";
    const usePass = document.createElement("input");
    usePass.type = "checkbox";
    const lab = el("label", "opt");
    lab.append(
      usePass,
      document.createTextNode(osT("Protect with a passphrase (needed to open it, also on another PC)")),
    );
    const p1 = input("password", "Passphrase (at least 10 characters)"),
      p2 = input("password", "Repeat the passphrase");
    p1.style.display = p2.style.display = "none";
    usePass.onchange = () => {
      p1.style.display = p2.style.display = usePass.checked ? "" : "none";
    };
    const err = el("div", "err");
    err.setAttribute("role", "alert");
    const save = btn("Save workspace", "pri", async () => {
      err.textContent = "";
      const name = nm.value.trim() || "Workspace";
      let pass = "";
      if (usePass.checked) {
        if (p1.value.length < PASSPHRASE_MIN) {
          err.textContent = "Use at least 10 characters for the passphrase.";
          return;
        }
        if (p1.value !== p2.value) {
          err.textContent = "The two passphrases are different.";
          return;
        }
        pass = p1.value;
      }
      const data = capture();
      if (!data.tabs.length) {
        err.textContent = "Open a session first.";
        return;
      }
      save.disabled = true;
      save.textContent = pass ? "Encrypting…" : "Saving…";
      const r = await call("save", { name, pass: pass || undefined, data });
      p1.value = p2.value = "";
      save.disabled = false;
      save.textContent = "Save workspace";
      if (!r.ok) {
        err.textContent = r.error || "Could not save";
        return;
      }
      toast("Saved workspace: " + r.name);
      draw();
    });
    const f = el("div");
    f.append(nm, lab, p1, p2, err, save);
    box.append(f);
    // list
    box.append(el("h3", "", "Saved workspaces"));
    const lst = el("div");
    box.append(lst);
    // templates
    box.append(el("h3", "", "Layouts"));
    box.append(
      el(
        "p",
        "note",
        "A layout opens new, empty sessions side by side in the folder you are in. It never stores folders, names or commands.",
      ),
    );
    const tl = el("div");
    box.append(tl);
    async function draw() {
      lst.textContent = "";
      lst.append(el("p", "note", "Loading…"));
      const r = await call("list");
      lst.textContent = "";
      if (!r.ok) {
        lst.append(el("p", "err", r.error || "Could not list"));
        return;
      }
      if (!r.items.length) lst.append(el("p", "note", "No saved workspaces yet."));
      for (const it of r.items.sort((a, b) => String(b.updated).localeCompare(String(a.updated)))) {
        const row = el("div", "rowx");
        const g = el("div", "grow");
        g.append(
          el("b", "", it.name),
          el(
            "small",
            "",
            it.count + " session" + (it.count === 1 ? "" : "s") + (it.updated ? " · " + when(it.updated) : ""),
          ),
        );
        const tag = el(
          "span",
          "tag",
          it.mode === "pass" ? "passphrase" : it.mode === "dpapi" ? osT("Windows account") : "damaged",
        );
        const rowErr = el("div", "err");
        rowErr.style.flexBasis = "100%";
        const pw = input("password", "Passphrase");
        pw.style.display = "none";
        pw.style.flex = "1 1 160px";
        const needPw = () => {
          if (it.mode !== "pass") return "";
          if (pw.style.display === "none") {
            pw.style.display = "";
            pw.focus();
            return null;
          }
          if (!pw.value) {
            pw.focus();
            return null;
          }
          return pw.value;
        };
        const op = btn("Open", "pri", async () => {
          rowErr.textContent = "";
          const p = needPw();
          if (p === null) return;
          op.disabled = true;
          op.textContent = it.mode === "pass" ? "Decrypting…" : "Opening…";
          const r = await openWorkspace(it, p);
          pw.value = "";
          op.disabled = false;
          op.textContent = "Open";
          if (!r.ok) {
            rowErr.textContent = r.error || "Could not open";
            return;
          }
          if (!r.cancelled) done();
        });
        const rn = btn("Rename", "", async () => {
          rowErr.textContent = "";
          const p = needPw();
          if (p === null) return;
          const ni = input("text", "New name");
          ni.value = it.name;
          ni.style.flex = "1 1 160px";
          const ok = btn("Save name", "pri", async () => {
            const r = await call("rename", { id: it.id, name: ni.value.trim() || it.name, pass: p || undefined });
            pw.value = "";
            if (!r.ok) {
              rowErr.textContent = r.error;
              return;
            }
            draw();
          });
          row.insertBefore(ni, rowErr);
          row.insertBefore(ok, rowErr);
          ni.focus();
        });
        const del = btn("Delete", "danger", async () => {
          if (!del.dataset.sure) {
            del.dataset.sure = "1";
            del.textContent = "Delete for good?";
            setTimeout(() => {
              if (del.isConnected) {
                del.dataset.sure = "";
                del.textContent = "Delete";
              }
            }, 4000);
            return;
          }
          const r = await call("delete", { id: it.id });
          if (!r.ok) {
            rowErr.textContent = r.error;
            return;
          }
          draw();
        });
        if (it.mode === "damaged") {
          op.disabled = true;
          rn.disabled = true;
        }
        row.append(g, tag, pw, op, rn, del, rowErr);
        lst.append(row);
      }
    }
    function drawT() {
      tl.textContent = "";
      for (const tp of BUILTIN.concat(userT())) {
        const row = el("div", "rowx");
        const g = el("div", "grow");
        g.append(
          el("b", "", tp.name),
          el(
            "small",
            "",
            tp.tabs.length +
              " session" +
              (tp.tabs.length === 1 ? "" : "s") +
              (tp.panes && tp.panes.length ? " · split" : ""),
          ),
        );
        row.append(
          g,
          btn("Open", "", () => {
            done();
            openTemplate(tp);
          }),
        );
        if (!BUILTIN.includes(tp))
          row.append(
            btn("Delete", "danger", () => {
              store.set(
                "wsTemplates",
                userT().filter(x => !(x.name === tp.name && JSON.stringify(x.tabs) === JSON.stringify(tp.tabs))),
              );
              drawT();
            }),
          );
        tl.append(row);
      }
      const tn = input("text", "Name of the layout");
      tn.style.flex = "1 1 160px";
      const row = el("div", "rowx");
      row.append(
        tn,
        btn("Save current layout", "", () => {
          saveTemplate(tn.value.trim() || "My layout");
          tn.value = "";
          drawT();
        }),
      );
      tl.append(row);
    }
    draw();
    drawT();
    return nm;
  }
  B.workspaces = { panel, capture, openSet, call };

  /* ---------- palette + settings ---------- */
  function page() {
    openSettings("workspaces");
    const i = document.querySelector("#set .wsp input");
    if (i) i.focus();
  }
  B.palette.push(
    { label: "Workspaces…", hint: "save and open sets of sessions", fn: page },
    { label: "Save workspace…", hint: "encrypted", fn: page },
  );
  for (const tp of BUILTIN)
    B.palette.push({ label: "Layout: " + tp.name, hint: "new sessions", fn: () => openTemplate(tp) });
  B.palette.push({
    label: "Save current layout…",
    hint: "",
    fn: () => ask("Name of the layout", "My layout", v => saveTemplate((v || "").trim() || "My layout")),
  });
  if (window.settingsSections && !settingsSections.some(s => s[0] === "workspaces")) {
    settingsSections.splice(
      Math.max(
        0,
        settingsSections.findIndex(s => s[0] === "keys"),
      ),
      0,
      ["workspaces", "Workspaces"],
    );
    settingsPages.workspaces = () => {
      const b = el("div", "wsp");
      fill(b, () => window.closeOverlays());
      return b;
    };
  }
})();
