/* Settings > API keys: keys of services for one project or all. Loaded by vault-boot.js. The window (app/VaultHost.cs) keeps the
   values; this page sends a new one and never gets one back. */
(function () {
  "use strict";
  const C = VaultCore,
    { el } = C,
    USES = { read: "Read through Chilli", all: "Everything the key may do, through Chilli", run: "Commands" };
  const css = el("style");
  css.textContent = `.vk small{color:var(--muted);overflow-wrap:anywhere}.vk .vgroup{margin:16px 0 6px;font-size:12px;color:var(--muted);overflow-wrap:anywhere}
#set .vk details.lc{padding:0;margin-bottom:6px}.vk details.lc>summary{display:flex;gap:10px;align-items:center;padding:10px 14px;cursor:pointer;list-style:none}
.vk summary::-webkit-details-marker{display:none}.vk details.lc>summary>span:first-child{flex:1;min-width:0}.vk summary b,.vk summary small{display:block}
.vk .vbody{padding:0 14px 12px}.vk .vbody>small{display:block;margin-bottom:4px}.vk .vstate{flex:none;font-size:12px;color:var(--muted)}.vk .vstate.good{color:var(--ok)}.vk .vstate.bad{color:var(--bad)}
.vk .vgr{display:flex;gap:8px;align-items:center;margin-top:6px;font-size:12px}.vk .vgr span{flex:1;min-width:0;overflow-wrap:anywhere}
.vk .vfree{align-items:center}.vk .vfree .note{flex:1 1 220px;margin:0}.vk .vbar{display:flex;gap:8px;flex-wrap:wrap;margin:10px 0 0}.vk .vchk{display:flex;gap:8px;align-items:flex-start;margin:8px 0;font-size:13px}
.vk .vpick{display:grid;grid-template-columns:repeat(auto-fill,minmax(150px,1fr));gap:6px;margin-top:10px}.vk .vpick button{height:36px;justify-content:flex-start}
.vk .vgoes{margin:10px 0;overflow-wrap:anywhere}.vk .vgoes b{display:block;font-size:15px}.vk .vgoes small{display:block}.vk .vgoes:empty{display:none}
.vk .vmore{margin-top:10px}.vk .vmore>summary{cursor:pointer;font-size:12px;color:var(--muted);margin-bottom:8px}
.vk .lerr{color:var(--bad);font-size:12px;margin:6px 0}.vk .lerr:empty{display:none}
.vk textarea{width:100%;min-height:90px;box-sizing:border-box;background:var(--bg);color:var(--fg);border:1px solid var(--line2);border-radius:6px;padding:8px;font:12px ui-monospace,Consolas,monospace}
@media(max-width:560px){#set .vk .lg{grid-template-columns:1fr}}`;
  document.head.append(css);

  const root = el("div", "vk");
  const opened = new Set(), // keys whose details are open
    testing = new Set();
  let data = null, // {broken, keys, services}
    draft = null, // the key in the form
    picking = false, // the list of services is open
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
  const serviceOf = id => data.services.find(s => s.id === id) || data.services[data.services.length - 1];
  function edit(k) {
    env = null;
    picking = false;
    draft = { value: "", ...k };
    say("");
    root.querySelector(`[data-f="${k.user ? "Password" : "Key"}"]`)?.focus();
  }
  const fresh = s =>
    edit({ id: "", service: s.id, name: s.name, url: s.url, header: s.header, user: "", folder: here(), run: false });
  // Service first, then only the key: the rest is known or stands under More
  function picker() {
    const box = el("div", "lc"),
      list = el("div", "vpick"),
      rows = data.services.map(s => {
        const b = button(s.label, () => fresh(s));
        b.dataset.q = s.label.toLowerCase();
        return b;
      });
    const find = field("Service", "", v => {
      const q = v.trim().toLowerCase();
      // "Another service" always stays: it fits whatever is not in the list
      rows.forEach((b, n) => (b.hidden = n < rows.length - 1 && !b.dataset.q.includes(q)));
    });
    find.querySelector("input").placeholder = "Search";
    list.append(...rows);
    const bar = el("div", "vbar");
    bar.append(
      button("Cancel", () => {
        picking = false;
        say("");
      }),
    );
    box.append(
      el("b", "", "Add a key"),
      el("p", "lhint", 'Or ask Claude: "Set up the API key for Umami". It finds the address, you only paste the key.'),
      find,
      list,
      bar,
    );
    return box;
  }
  function form() {
    const d = draft,
      s = serviceOf(d.service),
      login = !!(s.login || d.user),
      own = !s.url, // everyone has an address of their own
      box = el("div", "lc"),
      grid = el("div", "lg"),
      more = el("details", "vmore"),
      rest = el("div", "lg"),
      goes = el("div", "vgoes");
    const route = () => C.goesTo(goes, d.url);
    route();
    const address = field(
      "Address",
      d.url,
      v => {
        d.url = v;
        route();
      },
      { wide: true, hint: s.example },
    );
    if (own) grid.append(address);
    if (login) grid.append(field("User name", d.user, v => (d.user = v)));
    grid.append(
      field(login ? "Password" : "Key", d.value, v => (d.value = v), {
        secret: true,
        wide: !login,
        hint: d.id ? "Saved. Type to replace it" : "Paste it here",
      }),
    );
    rest.append(
      field("Name", d.name, v => (d.name = v), { hint: s.name }),
      project(d.folder, v => (d.folder = v)),
    );
    if (!own) rest.append(address);
    // a value that counts always has its field
    if (!login || d.header)
      rest.append(
        field("Header (empty: Authorization with Bearer)", d.header, v => (d.header = v), {
          wide: true,
          hint: "X-Api-Key",
        }),
      );
    if (!login)
      rest.append(field("User name (only when the service has one)", d.user, v => (d.user = v), { wide: true }));
    more.open = !!d.id || !!d.more;
    more.ontoggle = () => (d.more = more.open);
    more.append(
      el("summary", "", "More: name, project, header, commands"),
      rest,
      check(
        "Commands may use it",
        "For tests and scripts that need the key as a variable. The command itself can read it.",
        d.run,
        v => (d.run = v),
      ),
    );
    const err = el("div", "lerr", error);
    err.setAttribute("role", "alert");
    const save = button(
      "Save and test",
      () => {
        if (!d.id && !d.value.trim()) return say("value");
        if (login && !d.user.trim()) return say("user");
        busy = true;
        save.disabled = true;
        const { id, service, name, value, url, header, user, folder, run } = d;
        J({ t: "vault", op: "save", id, service, name, value, url, header, user, folder, run });
      },
      "pill go",
    );
    save.disabled = busy;
    const bar = el("div", "vbar");
    bar.append(
      save,
      button("Cancel", () => {
        draft = null;
        say("");
      }),
    );
    box.append(
      el("b", "", (d.id ? "Edit key: " : "Add a key: ") + s.label),
      el("p", "lhint", s.where),
      grid,
      goes,
      more,
      err,
      bar,
    );
    return box;
  }
  const say = why => {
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
    box.append(
      el("p", "lhint", "Commands can use these keys. For services that Chilli knows it adds the address too."),
    );
    env.names.forEach((n, i) => {
      const server = C.serverOf(env.urls[i] || "");
      box.append(
        check(cleanText(n, 80), server && "Also for requests to " + C.plain(server), env.chosen.has(n), on =>
          on ? env.chosen.add(n) : env.chosen.delete(n),
        ),
      );
    });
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
    const box = el("details", "lc"),
      top = el("summary"),
      words = el("span"),
      body = el("div", "vbody"),
      state = C.stateOf(k.state),
      s = serviceOf(k.service),
      mark = el(
        "span",
        "vstate" + (k.url && k.state ? (state.good ? " good" : " bad") : ""),
        testing.has(k.id) ? "Testing…" : k.url ? state.short : "Commands only",
      );
    words.append(
      el("b", "", cleanText(k.name, 80)),
      el("small", "", [s.id === "other" ? "" : s.label, C.plain(C.serverOf(k.url))].filter(Boolean).join(", ")),
    );
    top.append(words, mark);
    box.open = opened.has(k.id);
    box.ontoggle = () => (box.open ? opened.add(k.id) : opened.delete(k.id));
    const line = text => text && body.append(el("small", "", text));
    line(k.url && k.state ? state.long : "");
    line(k.url && "Chilli sends requests to " + C.plain(k.url));
    line(k.user && "Signs in as " + C.plain(k.user));
    line(k.header && "Sent in the header " + C.plain(k.header));
    line(k.test && "Tested with GET " + C.plain(k.url.replace(/\/$/, "") + k.test));
    line(k.run && "Commands may use it");
    const bar = el("div", "vbar"),
      act = (text, fn, cls) => {
        const b = button(text, fn, cls);
        b.setAttribute("aria-label", text + " " + k.name);
        bar.append(b);
        return b;
      };
    if (k.url)
      act("Test", () => {
        testing.add(k.id);
        J({ t: "vault", op: "test", id: k.id });
        draw();
      });
    act("Edit", () => edit(k));
    const del = act(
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
    for (const g of k.grants || []) {
      const r = el("div", "vgr"),
        b = button("Ask again", () => J({ t: "vault", op: "ungrant", id: k.id, folder: g.folder, use: g.use }));
      b.setAttribute("aria-label", "Ask again for " + k.name);
      r.append(el("span", "", "Always allowed: " + (USES[g.use] || g.use) + " in " + cleanText(g.folder, 300)), b);
      body.append(r);
    }
    body.append(bar);
    box.append(top, body);
    return box;
  }
  function draw() {
    const f = root.contains(document.activeElement) ? document.activeElement.dataset.f : "";
    root.textContent = "";
    root.append(
      el(
        "p",
        "note",
        "Save the keys of your services here instead of pasting them into a chat. Claude and other agents see the names. Chilli sends the requests" +
          (data && data.free ? "." : ", and asks you first."),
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
    else if (picking) root.append(picker());
    else {
      const bar = el("div", "vbar");
      bar.append(
        button(
          "Add key",
          () => {
            picking = true;
            say("");
            root.querySelector('[data-f="Service"]')?.focus();
          },
          "pill go",
        ),
        button("Import .env…", () => {
          env = { folder: here(), chosen: new Set() };
          say("");
        }),
      );
      root.append(bar);
      if (error) root.append(el("div", "lerr", error));
    }
    if (!data.keys.length && !draft && !env && !picking)
      root.append(el("p", "note", 'No keys yet. Add one, or ask Claude: "Set up the API key for Umami."'));
    if ((data.keys.length || data.free) && !draft && !env && !picking) root.append(freeRow());
    const groups = new Map();
    for (const k of data.keys)
      if (!draft || draft.id !== k.id) groups.set(k.folder, [...(groups.get(k.folder) || []), k]);
    for (const [folder, keys] of [...groups].sort((a, b) => (a[0] < b[0] ? -1 : 1)))
      root.append(el("div", "vgroup", folder ? cleanText(folder, 300) : "All projects"), ...keys.map(card));
    root.append(
      el(
        "p",
        "note",
        "This stops a key from getting into a chat by accident. It does not stop a program on this computer that really tries. Use keys with few rights, and replace keys you already pasted in a chat.",
      ),
    );
    if (f) root.querySelector(`[data-f="${CSS.escape(f)}"]`)?.focus();
  }

  // one switch for all keys, for work that goes on while nobody is there to answer
  function freeRow() {
    const on = !!data.free,
      row = el("div", "vbar vfree");
    row.append(
      el(
        "p",
        "note",
        (on
          ? "Questions are off for all keys. What you always allowed stays allowed when you turn them on again. "
          : "") +
          "Without questions, Claude and other agents do whatever your keys may do, also change and delete, also while you are away.",
      ),
      button(on ? "Ask me again" : "Use keys without asking", e => {
        if (!e.isTrusted) return;
        if (on) return J({ t: "vault", op: "free", on: false });
        window.choose(
          "Use all keys without asking?",
          'Every agent in your sessions can then do whatever your saved keys may do, also change and delete, also with keys you add later. Something an agent reads, such as a web page, could mislead it. A command can also read and copy a key that has "Commands may use it": replace that key if something went wrong. So give keys only the rights they need. Claude Code sessions that are open now may still ask for a while.',
          [
            ["Cancel", ""],
            ["Use without asking", "danger", () => J({ t: "vault", op: "free", on: true })],
          ],
          true, // Enter does not turn it on
        );
      }),
    );
    return row;
  }

  function show(box) {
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
      env.urls = o.urls || [];
      env.chosen = new Set(env.names || []);
      return draw();
    }
    if (o.t === "vaultSaved") {
      // deleting a key or its "always" is answered in the same way; a form that is open stays
      if (busy && !o.why) draft = env = null;
      busy = false;
      return say(o.why || "");
    }
    if (o.t === "vaultTested") {
      testing.delete(o.id);
      return draw();
    }
    // typing goes on while a list arrives: the form is drawn from the draft
    data = {
      broken: !!o.broken,
      free: o.free === true,
      keys: Array.isArray(o.keys) ? o.keys : [],
      services: o.services || [],
    };
    draw();
  }
  window.VaultUI = { show, message };
})();
