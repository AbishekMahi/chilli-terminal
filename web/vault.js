/* Settings > API keys: keys of services for one project or all. Loaded by vault-boot.js. The window (app/VaultHost.cs) keeps the
   values; this page sends a new one and never gets one back. */
(function () {
  "use strict";
  const C = VaultCore,
    USES = { read: "Read through Chilli", run: "Commands" };
  const el = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x !== undefined) e.textContent = x;
    return e;
  };
  const css = el("style");
  css.textContent = `.vk .lc{margin-bottom:8px}.vk .lc small{color:var(--muted);overflow-wrap:anywhere}
.vk .vhead{display:flex;gap:8px;align-items:center;flex-wrap:wrap}.vk .vhead>span{flex:1 1 200px;min-width:0;display:flex;flex-direction:column}
.vk .vgr{display:flex;gap:8px;align-items:center;margin-top:6px;font-size:12px}.vk .vgr span{flex:1;min-width:0;overflow-wrap:anywhere}
.vk .vbar{display:flex;gap:8px;flex-wrap:wrap;margin:10px 0}.vk .vchk{display:flex;gap:8px;align-items:flex-start;margin:6px 0;font-size:13px}
.vk .vgoes{margin:6px 0 10px;overflow-wrap:anywhere}.vk .vgoes b{display:block;font-size:15px}.vk .vgoes:empty{display:none}
.vk .lerr{color:var(--bad);font-size:12px;margin:6px 0}.vk .lerr:empty{display:none}
.vk textarea{width:100%;min-height:90px;box-sizing:border-box;background:var(--bg);color:var(--fg);border:1px solid var(--line2);border-radius:6px;padding:8px;font:12px ui-monospace,Consolas,monospace}
@media(max-width:560px){#set .vk .lg{grid-template-columns:1fr}}`;
  document.head.append(css);

  const root = el("div", "vk");
  let data = null, // {broken, keys}
    draft = null, // the key in the form
    from = null, // {by, note} when a session prepared it
    said = "",
    env = null, // {paste, names, chosen, folder, error}
    error = "",
    busy = false,
    folders = [], // chosen with "Choose…" and not used by a key yet
    onFolder = null;

  const here = () => {
    const t = active;
    return t && !t.machine && isLocalDrivePath(t.cwd || "") ? t.cwd : "";
  };
  const button = (text, fn, cls = "pill") => {
    const b = el("button", cls, text);
    b.type = "button";
    b.onclick = fn;
    return b;
  };
  function field(label, value, fn, more = {}) {
    const w = el("label", "lf" + (more.wide ? " wide" : "")),
      i = el("input");
    w.append(el("span", "", label), i);
    i.type = more.secret ? "password" : "text";
    i.autocomplete = more.secret ? "new-password" : "off";
    i.spellcheck = false;
    i.placeholder = more.hint || "";
    i.value = value;
    i.dataset.f = label;
    i.oninput = () => fn(i.value);
    i.onkeydown = e => e.stopPropagation();
    return w;
  }
  function choice(label, options, value, fn) {
    const w = el("label", "lf"),
      s = el("select");
    w.append(el("span", "", label), s);
    for (const [v, t] of options) {
      const o = el("option", "", t);
      o.value = v;
      s.append(o);
    }
    s.value = value;
    s.dataset.f = label;
    s.onchange = () => fn(s.value);
    return w;
  }
  const PICK = "\u0000pick";
  function project(value, fn) {
    const all = [...new Set([value, here(), ...folders, ...((data && data.keys) || []).map(k => k.folder)])].filter(
      Boolean,
    );
    return choice(
      "Project",
      [["", "All projects"], ...all.map(f => [f, cleanText(f, 300)]), [PICK, "Choose a folder…"]],
      value,
      v => {
        if (v !== PICK) return fn(v);
        onFolder = path => {
          folders.push(path);
          fn(path);
          draw();
        };
        J({ t: "start", op: "pick", path: value || here(), go: "launchVault" });
        draw();
      },
    );
  }
  function check(label, note, on, fn) {
    const w = el("label", "vchk"),
      c = el("input"),
      t = el("span");
    c.type = "checkbox";
    c.checked = on;
    c.onchange = () => fn(c.checked);
    t.append(el("div", "", label));
    if (note) t.append(el("small", "", note));
    w.append(c, t);
    return w;
  }

  /* ---------- one key ---------- */
  const fresh = service => ({
    id: "",
    service,
    name: C.SERVICES[service].name,
    value: "",
    url: service === "posthog" ? C.SERVICES.posthog.url : "", // the same for everyone; Coolify runs on the user's own server
    header: "",
    folder: here(),
    run: false,
  });
  function form() {
    const d = draft,
      s = C.serviceOf(d.service),
      box = el("div", "lc"),
      grid = el("div", "lg");
    grid.append(
      choice(
        "Service",
        Object.entries(C.SERVICES).map(([k, x]) => [k, x.label]),
        d.service,
        v => {
          if (d.name === s.name) d.name = C.SERVICES[v].name;
          if (!d.url || d.url === s.url) d.url = v === "posthog" ? C.SERVICES.posthog.url : "";
          d.service = v;
          if (v !== "other") d.header = ""; // its field is gone, so it must not count
          draw();
        },
      ),
      project(d.folder, v => (d.folder = v)),
      field("Name", d.name, v => (d.name = v), { hint: s.name }),
      field("Key", d.value, v => (d.value = v), {
        secret: true,
        hint: d.id ? "Saved. Type to replace it" : "Paste it here",
      }),
      field(
        "Address",
        d.url,
        v => {
          d.url = v;
          route();
        },
        { wide: true, hint: s.url },
      ),
    );
    if (d.service === "other")
      grid.append(
        field("Header (empty: Authorization with Bearer)", d.header, v => (d.header = v), {
          wide: true,
          hint: "X-Api-Key",
        }),
      );
    box.append(el("b", "", d.id ? "Edit key" : "Add a key"));
    if (from)
      box.append(el("p", "lhint", "Session " + from.by + " filled this in. Check it before you paste the key."));
    // a long address hides its end in the field below
    const goes = el("div", "vgoes");
    const route = () => {
      goes.textContent = "";
      const server = C.serverOf(d.url);
      if (server)
        goes.append(
          el("small", "", "Your key is sent to this server"),
          el("b", "", C.plain(server)),
          el("small", "", C.plain(d.url)),
        );
      if (C.openAddress(d.url))
        goes.append(el("small", "", "This address starts with http://, so others in the network can read the key."));
    };
    route();
    box.append(goes);
    box.append(
      el("p", "lhint", s.hint),
      grid,
      check(
        "Commands may use it",
        "For tests and scripts that need the key as a variable. The command itself can read it.",
        d.run,
        v => (d.run = v),
      ),
    );
    if (from && from.note)
      box.append(el("p", "lhint", "Note of session " + from.by + ', not of Chilli: "' + C.plain(from.note) + '"'));
    const err = el("div", "lerr", error);
    err.setAttribute("role", "alert");
    const save = button(
      "Save key",
      () => {
        if (!d.id && !d.value.trim()) return say("value");
        busy = true;
        save.disabled = true;
        J({ t: "vault", op: "save", ...d });
      },
      "pill go",
    );
    save.disabled = busy;
    const bar = el("div", "vbar");
    bar.append(
      save,
      button("Cancel", () => {
        draft = from = null;
        say("");
      }),
    );
    box.append(err, bar);
    return box;
  }
  const say = why => {
    said = "";
    error = why ? C.problemText(why) : "";
    draw();
  };

  /* ---------- a .env file ---------- */
  function importBox() {
    const box = el("div", "lc");
    box.append(el("b", "", "Import from .env"));
    const err = el("div", "lerr", env.error || error);
    err.setAttribute("role", "alert");
    const bar = el("div", "vbar"),
      cancel = button("Cancel", () => {
        env = null;
        J({ t: "vault", op: "envDrop" });
        say("");
      });
    if (!env.names) {
      const area = el("textarea");
      area.placeholder = "NAME=value";
      area.spellcheck = false;
      area.setAttribute("aria-label", "Text of a .env file");
      area.onkeydown = e => e.stopPropagation();
      bar.append(
        button("Read the text", () => J({ t: "vault", op: "envText", text: area.value })),
        button("Choose a file…", () => J({ t: "vault", op: "envFile" })),
        cancel,
      );
      box.append(
        el("p", "lhint", "Paste the lines here or choose the file. You pick the keys in the next step."),
        area,
        err,
        bar,
      );
      return box;
    }
    box.append(el("p", "lhint", "Commands can use these keys. For Coolify or PostHog add the address after this."));
    for (const n of env.names)
      box.append(check(cleanText(n, 80), "", env.chosen.has(n), on => (on ? env.chosen.add(n) : env.chosen.delete(n))));
    const add = button(
      "Save the ticked keys",
      () => {
        if (!env.chosen.size) return say("none");
        busy = true;
        add.disabled = true;
        J({ t: "vault", op: "envAdd", names: [...env.chosen], folder: env.folder });
      },
      "pill go",
    );
    add.disabled = busy;
    bar.append(add, cancel);
    box.append(
      project(env.folder, v => (env.folder = v)),
      err,
      bar,
      el(
        "p",
        "lhint",
        "The .env file stays where it is. An agent in that folder can still read it, so delete it if you do not need it.",
      ),
    );
    return box;
  }

  /* ---------- the list ---------- */
  function card(k) {
    const box = el("div", "lc"),
      head = el("div", "vhead"),
      words = el("span"),
      ways = [k.url ? "Chilli sends requests to " + k.url : "", k.run ? "Commands may use it" : ""]
        .filter(Boolean)
        .join(". ");
    words.append(
      el("b", "", cleanText(k.name, 80)),
      el("small", "", C.serviceOf(k.service).label + ", " + (k.folder ? cleanText(k.folder, 300) : "all projects")),
      el("small", "", cleanText(ways, 700)),
    );
    const del = button(
      "Delete",
      () => {
        if (del.dataset.sure) return J({ t: "vault", op: "delete", id: k.id });
        del.dataset.sure = "1";
        del.textContent = "Sure?";
        setTimeout(() => {
          delete del.dataset.sure;
          del.textContent = "Delete";
        }, 3000);
      },
      "pill danger",
    );
    const edit = button("Edit", () => {
      env = from = null;
      draft = {
        id: k.id,
        service: k.service,
        name: k.name,
        value: "",
        url: k.url,
        header: k.header,
        folder: k.folder,
        run: k.run,
      };
      say("");
    });
    edit.setAttribute("aria-label", "Edit " + k.name);
    del.setAttribute("aria-label", "Delete " + k.name);
    head.append(words, edit, del);
    box.append(head);
    for (const g of k.grants || []) {
      const r = el("div", "vgr"),
        b = button("Ask again", () => J({ t: "vault", op: "ungrant", id: k.id, folder: g.folder, use: g.use }));
      b.setAttribute("aria-label", "Ask again for " + k.name);
      r.append(el("span", "", "Always allowed: " + (USES[g.use] || g.use) + " in " + cleanText(g.folder, 300)), b);
      box.append(r);
    }
    return box;
  }
  function draw() {
    const f = root.contains(document.activeElement) ? document.activeElement.dataset.f : "";
    root.textContent = "";
    root.append(
      el(
        "p",
        "note",
        "Save the keys of your services here instead of pasting them into a chat. Claude and other agents see the names. Chilli sends the requests, and asks you first.",
      ),
      el(
        "p",
        "note",
        "This stops a key from getting into a chat by accident. It does not stop a program on this computer that really tries. Use keys with few rights, and replace keys you already pasted in a chat.",
      ),
    );
    if (!data) return void root.append(el("p", "note", "Loading…"));
    if (data.broken) {
      const b = button(
        "Delete them and start again",
        () => {
          if (b.dataset.sure) return J({ t: "vault", op: "forget" });
          b.dataset.sure = "1";
          b.textContent = "Sure? This cannot be undone";
        },
        "pill danger",
      );
      root.append(
        el(
          "p",
          "note",
          "The saved keys cannot be opened. This happens when the file was copied from another computer or user.",
        ),
        b,
      );
      return;
    }
    if (draft) root.append(form());
    else if (env) root.append(importBox());
    else {
      const bar = el("div", "vbar");
      const add = (label, service, cls) =>
        button(
          label,
          () => {
            draft = fresh(service);
            from = null;
            say("");
          },
          cls,
        );
      bar.append(
        add("Add Coolify", "coolify"),
        add("Add PostHog", "posthog"),
        add("Add another key", "other"),
        button("Import .env…", () => {
          env = { folder: here(), chosen: new Set() };
          say("");
        }),
      );
      root.append(bar);
      if (error) root.append(el("div", "lerr", error));
      if (said) {
        const p = el("p", "note", said);
        p.setAttribute("role", "status");
        root.append(p);
      }
    }
    if (!data.keys.length && !draft && !env)
      root.append(
        el("p", "note", 'No keys yet. After you add one, ask Claude for example: "Look at my Coolify applications."'),
      );
    for (const k of data.keys) if (!draft || draft.id !== k.id) root.append(card(k));
    if (f) root.querySelector(`[data-f="${CSS.escape(f)}"]`)?.focus();
  }

  function show(box) {
    said = "";
    box.append(root);
    if (!data) draw();
    J({ t: "vault", op: "list" });
  }
  function message(o) {
    if (o.t === "startFolder") {
      const f = onFolder;
      onFolder = null;
      if (f && o.ok && !o.cancelled) f(String(o.path));
      return;
    }
    if (o.t === "vaultFound") {
      if (!env) return;
      env.error = !o.ok
        ? "This file could not be read. It can have up to 256 KB."
        : !o.names.length
          ? "No NAME=value lines found."
          : "";
      env.names = o.ok && o.names.length ? o.names.map(String) : null;
      env.chosen = new Set(env.names || []);
      return draw();
    }
    if (o.t === "vaultSaved") {
      // deleting a key or its "always" is answered in the same way; a form that is open stays
      const by = busy && !o.why && draft && from ? from.by : 0;
      if (busy && !o.why) draft = env = from = null;
      busy = false;
      say(o.why || "");
      if (by) {
        said = "Key saved. Tell session " + by + " that it can go on.";
        draw();
      }
      return;
    }
    // typing goes on while a list arrives: the form is drawn from the draft
    data = { broken: !!o.broken, keys: Array.isArray(o.keys) ? o.keys : [] };
    draw();
  }
  // a: what a session asked for, checked by app/VaultAgent.cs. The key itself is never in it
  function prepare(a) {
    env = null;
    busy = false;
    from = { by: a.by, note: String(a.note || "") };
    draft = {
      id: "",
      service: a.service,
      name: a.names[0],
      value: "",
      url: a.address || "",
      header: a.header || "",
      folder: a.folder,
      run: a.run === true,
    };
    say("");
    setTimeout(() => root.querySelector('[data-f="Key"]')?.focus(), 0);
  }
  window.VaultUI = { show, message, prepare };
})();
