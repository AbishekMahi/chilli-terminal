// The Machines dialog, adding a machine, and the questions ssh asks (fingerprint, passphrase). Loaded on first use by
// machines-boot.js. Everything a machine or ssh says is shown as plain text (textContent, cleaned).
(function () {
  "use strict";
  const X = window.Machines,
    B = window.PageExtras,
    el = B.el;
  const ONLINE_CHECK_MS = 60000;
  const PASSPHRASE_MIN = 8;
  let dlg = null,
    redraw = null,
    timer = 0;
  if (!document.querySelector('link[href="machines.css"]')) {
    const l = document.createElement("link");
    l.rel = "stylesheet";
    l.href = "machines.css";
    document.head.appendChild(l);
  }
  const btn = (t, cls, fn, tip) => {
    const b = el("button", "pill" + (cls ? " " + cls : ""), t);
    b.type = "button";
    b.onclick = fn;
    if (tip) b.title = tip;
    return b;
  };
  const P = (t, cls) => el("p", cls || "note", t);
  const field = (label, ph, type, val) => {
    const w = el("label", "mf"),
      i = document.createElement("input");
    i.type = type || "text";
    i.placeholder = ph || "";
    i.value = val || "";
    i.spellcheck = false;
    i.autocomplete = type === "password" ? "new-password" : "off";
    w.append(el("span", "", label), i);
    w.input = i;
    return w;
  };
  const radio = (name, opts, val, on) => {
    const g = el("div", "mr");
    g.setAttribute("role", "radiogroup");
    g.value = val;
    for (const [v, t, d] of opts) {
      const l = el("label", "mo"),
        i = document.createElement("input");
      i.type = "radio";
      i.name = name;
      i.checked = v === val;
      i.onchange = () => {
        g.value = v;
        on && on(v);
      };
      const s = el("span");
      s.append(el("b", "", t));
      if (d) s.append(el("small", "", d));
      l.append(i, s);
      g.append(l);
    }
    return g;
  };
  const copyBox = (text, what) => {
    const w = el("div", "mcopy"),
      p = el("pre", "", text);
    p.tabIndex = 0;
    p.setAttribute("aria-label", what);
    const b = btn("Copy", "pri", () => {
      navigator.clipboard.writeText(text);
      b.textContent = "Copied";
      setTimeout(() => (b.textContent = "Copy"), 1500);
    });
    w.append(p, b);
    return w;
  };
  // one layer: Esc and the x close it; Tab stays inside
  function layer(title, onClose, cls) {
    const w = el("div", "b5dlg mach" + (cls ? " " + cls : "")),
      box = el("div", "box"),
      h = el("div", "head");
    w.setAttribute("role", "dialog");
    w.setAttribute("aria-modal", "true");
    w.setAttribute("aria-label", title);
    const x = el("button", "ib");
    x.type = "button";
    x.innerHTML = svg("close");
    x.title = "Close (Esc)";
    x.setAttribute("aria-label", "Close");
    x.onclick = () => w.shut();
    h.append(el("h2", "", title), x);
    const body = el("div");
    box.append(h, body);
    w.append(box);
    w.shut = () => {
      if (!w.isConnected) return;
      document.removeEventListener("keydown", key, true);
      document.removeEventListener("focusin", keep, true);
      w.remove();
      onClose && onClose();
      termFocus();
    };
    const top = () => {
      const l = document.querySelectorAll(".b5dlg");
      return l[l.length - 1] === w && !document.querySelector("#cfm");
    };
    const key = e => {
      if (!top()) return;
      if (e.key === "Escape") {
        e.preventDefault();
        e.stopPropagation();
        w.shut();
      } else if (e.key === "Tab") {
        const f = [...w.querySelectorAll("button,input,textarea,select,pre[tabindex]")].filter(
          n => !n.disabled && n.offsetParent,
        );
        if (!f.length) return;
        const i = f.indexOf(document.activeElement);
        if (e.shiftKey ? i <= 0 : i === f.length - 1 || i < 0) {
          e.preventDefault();
          f[e.shiftKey ? f.length - 1 : 0].focus();
        }
      }
    };
    // whatever takes the keyboard away while this is open (a session that ends, a file that loads) gives it back at once: a passphrase never lands elsewhere
    let last = null;
    const keep = e => {
      if (w.contains(e.target)) last = e.target;
      else if (top())
        (last && last.isConnected ? last : w.querySelector("input:not([type=radio]),button") || x).focus();
    };
    document.addEventListener("focusin", keep, true);
    document.addEventListener("keydown", key, true);
    document.body.append(w);
    w.body = body;
    w.title2 = h.firstChild;
    setTimeout(() => {
      if (!w.contains(document.activeElement)) (body.querySelector("input:not([type=radio]),button") || x).focus();
    }, 0);
    return w;
  }
  function close() {
    if (dlg) dlg.shut();
  }
  function shell(title) {
    if (!dlg || !dlg.isConnected) {
      dlg = layer(title, () => {
        dlg = null;
        clearInterval(timer);
        X.hooks.delete(onList);
        redraw = null;
      });
      X.hooks.add(onList);
      X.send("online");
      clearInterval(timer);
      timer = setInterval(() => document.hidden || X.send("online"), ONLINE_CHECK_MS);
    }
    dlg.setAttribute("aria-label", title);
    dlg.title2.textContent = title;
    dlg.body.textContent = "";
    redraw = null;
    return dlg.body;
  }
  const onList = () => {
    if (redraw) redraw();
  };

  /* ---------- the list ---------- */
  function statusOf(m) {
    if (m.connected) return ["on", "Connected"];
    if (m.key === "chilli" && !m.hasKey) return ["", "Not set up yet"];
    const o = X.online[m.id];
    return o === true ? ["up", "Online"] : o === false ? ["off", "No answer"] : ["", "Not checked"];
  }
  const openRows = new Set();
  function panel(v) {
    if (v && v.setup) return setup(v.setup);
    if (v && v.add) return add();
    const b = shell("Machines");
    b.append(
      P(
        "Open terminals and files on your own servers and laptops. The connection goes straight there: no account, nobody in between.",
      ),
    );
    if (X.missing()) b.append(el("div", "warn", X.missing()));
    const list = el("div", "mlist");
    b.append(list);
    const foot = el("div", "mfoot");
    foot.append(btn("Add machine…", "pri", () => add()));
    b.append(foot);
    redraw = () => {
      const L = X.list(),
        keep = document.activeElement && list.contains(document.activeElement) ? document.activeElement.dataset.k : "";
      if (list.querySelector("input")) return;
      list.textContent = "";
      if (!L.length) list.append(P("No machines yet. Add one to open a terminal or files on it."));
      for (const m of L) list.append(row(m));
      if (keep) {
        const f = [...list.querySelectorAll("[data-k]")].find(n => n.dataset.k === keep);
        f && f.focus();
      }
    };
    redraw();
  }
  function row(m) {
    const r = el("div", "rowx mrow"),
      g = el("div", "grow"),
      s = statusOf(m),
      err = el("div", "err");
    err.setAttribute("role", "alert");
    err.style.flexBasis = "100%";
    const name = cleanText(m.name, 60),
      K = (b, k) => {
        b.dataset.k = m.id + k;
        return b;
      };
    const t = el("b", "", name);
    t.title = name;
    const st = el("small", "mst " + s[0]);
    st.append(
      el("i"),
      el("span", "", s[1] + " · " + cleanText(m.address, 120) + (m.system ? " · " + cleanText(m.system, 20) : "")),
    );
    st.title = cleanText(m.address, 200) + (s[1] === "Online" ? " (something answers on its SSH port)" : "");
    g.append(t, st);
    const kind = el("span", "tag", m.access === "folders" ? "Only these folders" : "Whole machine");
    kind.title =
      m.access === "folders"
        ? "The other machine itself locks this login into the folders you picked. Chilli checks that before it shows files."
        : "This login can read and change everything its user can.";
    r.append(g, kind);
    if (m.key === "chilli" && !m.hasKey)
      r.append(
        K(
          btn("Finish setup…", "pri", () => setup(m.id)),
          "s",
        ),
      );
    else {
      if (m.access !== "folders")
        r.append(
          K(
            btn("Terminal", "", () => {
              close();
              X.terminal(m.id);
            }),
            "t",
          ),
        );
      r.append(
        K(
          btn("Files", "", () => {
            close();
            X.files(m.id);
          }),
          "f",
        ),
      );
    }
    const more = el("button", "ib");
    K(more, "m");
    more.type = "button";
    more.innerHTML = svg("more");
    more.title = "More actions";
    more.setAttribute("aria-label", "More actions for " + name);
    more.setAttribute("aria-expanded", openRows.has(m.id));
    more.onclick = () => {
      openRows.has(m.id) ? openRows.delete(m.id) : openRows.add(m.id);
      redraw && redraw();
    };
    r.append(more);
    if (openRows.has(m.id)) {
      const x = el("div", "mmore");
      if (m.hasKey || m.key === "mine") {
        const c = K(
          btn("Check", "", async () => {
            c.disabled = true;
            c.textContent = "Checking…";
            err.textContent = "";
            const o = await X.call("check", { mid: m.id });
            c.disabled = false;
            c.textContent = "Check";
            if (o.error) {
              if (o.kind === "changed") return changed(m.id, o.error);
              err.textContent = o.error;
              return;
            }
            result(out, m, o.data);
          }),
          "c",
        );
        c.title = "Connects once: is tmux there, what still runs, is the folder limit in place";
        x.append(c);
      }
      if (m.hasKey)
        x.append(
          K(
            btn("Setup line", "", () => setup(m.id)),
            "l",
          ),
        );
      x.append(
        K(
          btn("Rename", "", () =>
            ask("Rename machine", name, v => {
              v = (v || "").trim();
              if (v) X.call("rename", { mid: m.id, name: v });
            }),
          ),
          "r",
        ),
      );
      if (m.unlocked)
        x.append(
          K(
            btn(
              "Lock",
              "",
              () =>
                choose(
                  "Lock " + name + "?",
                  "Forgets the passphrase and ends every connection to it" +
                    (m.tmux === "yes" ? ". Work in tmux keeps running there." : ". What runs in its sessions ends."),
                  [
                    ["Cancel", null],
                    ["Lock", "danger", () => X.call("lock", { mid: m.id })],
                  ],
                ),
              "Forget the passphrase and disconnect now",
            ),
            "k",
          ),
        );
      x.append(
        K(
          btn("Remove…", "danger", () => remove(m)),
          "d",
        ),
      );
      const out = el("div", "mout");
      r.append(x, out);
    }
    r.append(err);
    return r;
  }
  function result(out, m, d) {
    out.textContent = "";
    if (m.access === "folders")
      return out.append(P("The folder limit is in place: no commands, and the rest of the disk is not visible."));
    out.append(
      P(
        d.tmux === "yes"
          ? "tmux is installed: sessions survive a lost connection."
          : "tmux is not installed: if the connection drops, what runs in a session ends. Installing tmux there fixes that.",
      ),
    );
    for (const s of d.running || []) {
      const r = el("div", "mrun");
      r.append(
        el(
          "span",
          "",
          "Session " +
            s +
            (tabs.some(t => t.machine && t.machine.slot === s) ? " (open here)" : " is still running there"),
        ),
        btn("Open", "", () => {
          close();
          X.terminal(m.id, s);
        }),
        btn("End", "danger", () =>
          choose("End this session?", "What runs in it on " + cleanText(m.name, 60) + " is stopped.", [
            ["Cancel", null],
            [
              "End session",
              "danger",
              async () => {
                const o = await X.call("end", { mid: m.id, slot: s });
                if (o.error) toast(o.error, "err");
                else r.remove();
              },
            ],
          ]),
        ),
      );
      out.append(r);
    }
  }
  function remove(m) {
    const name = cleanText(m.name, 60);
    choose(
      "Remove " + name + "?",
      m.key === "chilli"
        ? "Deletes Chilli's key for it and ends its connections. Files on the machine are not touched."
        : "Takes it off the list. Your own keys and ssh settings are not touched.",
      [
        ["Cancel", null],
        [
          "Remove machine",
          "danger",
          async () => {
            const o = await X.call("remove", { mid: m.id });
            for (const t of tabs.slice()) if (t.machine && t.machine.mid === m.id) closeTab(t);
            if (o.error) return toast(o.error, "err");
            if (!o.data || !o.data.line) return panel();
            const b = shell("Removed " + name);
            b.append(
              P("Chilli's key is deleted. The other machine still lists it. To clean up, run this there:"),
              copyBox(o.data.line, "Command for the other machine"),
            );
            const f = el("div", "mfoot");
            f.append(btn("Done", "pri", () => panel()));
            b.append(f);
          },
        ],
      ],
    );
  }

  /* ---------- add ---------- */
  async function add() {
    const b = shell("Add a machine"),
      err = el("div", "err");
    err.setAttribute("role", "alert");
    const nm = field("Name", "Home server"),
      host = field("Address", "192.168.1.20 or server.example.com"),
      user = field("User on that machine", "the name you log in with"),
      port = field("Port", "22", "text", "22"),
      p1 = field("Passphrase", "at least 8 characters, a few words", "password"),
      p2 = field("Passphrase again", "", "password");
    const addr = el("div", "mgrid");
    addr.append(host, port);
    let from = null;
    const own = el("div");
    const acc = radio(
      "macc",
      [
        ["full", "Whole machine", "Terminal and all files that user can reach."],
        [
          "folders",
          "Only folders I pick",
          "Files only, no terminal. The other machine enforces it. Needs a one-time setup there (Linux, as admin).",
        ],
      ],
      "full",
      draw,
    );
    const key = radio(
      "mkey",
      [
        [
          "chilli",
          "Make a new key for this machine",
          "Best. You add one line on the other machine; it opens nothing else.",
        ],
        ["mine", "Use the keys I already have", "ssh uses them. Chilli never opens or copies them."],
      ],
      "chilli",
      draw,
    );
    const pw = el("div");
    pw.append(
      P(
        "The passphrase protects the key if this laptop is stolen. Chilli asks for it once each time it starts and never saves it. It cannot be recovered.",
      ),
      p1,
      p2,
    );
    const keyBox = el("div");
    keyBox.append(el("h3", "", "Key"), key);
    own.append(addr, user, el("h3", "", "What may Chilli reach?"), acc, keyBox, pw);
    function draw() {
      const f = acc.value === "folders";
      keyBox.hidden = f;
      pw.hidden = !f && key.value !== "chilli";
      if (f && !/^chilli-/.test(user.input.value)) user.input.value = "chilli-files";
      if (!f && /^chilli-/.test(user.input.value)) user.input.value = "";
      user.firstChild.textContent = f ? "New user for this (made in the next step)" : "User on that machine";
    }
    const pick = el("div");
    b.append(pick, nm, own, err);
    draw();
    const go = btn("Continue", "pri", async () => {
      err.textContent = "";
      const alias = from && from.value;
      const k = alias ? "mine" : acc.value === "folders" ? "chilli" : key.value;
      if (!alias && acc.value === "folders" && !/^chilli-[a-z0-9]/.test(user.input.value.trim()))
        return (
          (err.textContent =
            "Use a new user whose name starts with chilli-, like chilli-files. Your own login stays as it is."),
          user.input.focus()
        );
      if (k === "chilli") {
        if (p1.input.value.length < PASSPHRASE_MIN)
          return (
            (err.textContent =
              "Use at least 8 characters for the passphrase. A few random words are easy to remember."),
            p1.input.focus()
          );
        if (p1.input.value !== p2.input.value)
          return ((err.textContent = "The two passphrases are different."), p2.input.focus());
      }
      go.disabled = true;
      const o = await X.call("add", {
        name: nm.input.value.trim() || alias || host.input.value.trim(),
        host: host.input.value.trim(),
        user: user.input.value.trim(),
        port: +port.input.value || 0,
        alias: alias || undefined,
        key: k,
        access: alias ? "full" : acc.value,
      });
      if (o.error) {
        go.disabled = false;
        return (err.textContent = o.error);
      }
      if (k === "chilli") {
        go.textContent = "Making the key…";
        const r = await X.call("makeKey", { mid: o.data.id, pass: p1.input.value });
        p1.input.value = p2.input.value = "";
        if (r.error) {
          await X.call("remove", { mid: o.data.id });
          go.disabled = false;
          go.textContent = "Continue";
          return (err.textContent = r.error);
        }
        return setup(o.data.id);
      }
      p1.input.value = p2.input.value = "";
      setup(o.data.id);
    });
    const f = el("div", "mfoot");
    f.append(
      btn("Cancel", "", () => panel()),
      go,
    );
    b.append(f);
    nm.input.focus();
    const h = await X.call("hosts");
    if (!b.contains(pick) || !h.data || !h.data.length) return;
    from = document.createElement("select");
    from.className = "msel";
    for (const [v, t] of [["", "Type the address myself"], ...h.data.map(x => [x, "From my ssh settings: " + x])]) {
      const op = document.createElement("option");
      op.value = v;
      op.textContent = t;
      from.append(op);
    }
    from.onchange = () => {
      own.hidden = !!from.value;
      if (from.value && !nm.input.value) nm.input.value = from.value;
    };
    const l = el("label", "mf");
    l.append(el("span", "", "Machine"), from);
    pick.append(l);
  }

  /* ---------- the line for the other machine, then the first connection ---------- */
  async function setup(mid) {
    const m = X.get(mid);
    if (!m) return panel();
    const name = cleanText(m.name, 60),
      b = shell(m.key === "mine" ? "Connect to " + name : "Set up " + name),
      err = el("div", "err"),
      out = el("div", "mout");
    err.setAttribute("role", "alert");
    if (m.key === "chilli" && !m.hasKey) {
      const p1 = field("Passphrase", "at least 8 characters", "password"),
        p2 = field("Passphrase again", "", "password");
      b.append(P("This machine has no key yet. Choose a passphrase for a new one."), p1, p2, err);
      const g = btn("Make the key", "pri", async () => {
        if (p1.input.value !== p2.input.value) return (err.textContent = "The two passphrases are different.");
        g.disabled = true;
        const r = await X.call("makeKey", { mid, pass: p1.input.value });
        g.disabled = false;
        if (r.error) return (err.textContent = r.error);
        setTimeout(() => setup(mid), 150);
      });
      const f = el("div", "mfoot");
      f.append(
        btn("Later", "", () => panel()),
        g,
      );
      b.append(f);
      p1.input.focus();
      return;
    }
    if (m.key === "chilli" && m.access !== "folders") {
      const s = await X.call("setup", { mid });
      if (s.error) return b.append(P(s.error, "err"));
      b.append(
        P("1. On the other machine, as " + cleanText(m.user, 64) + ", paste this and press Enter:"),
        copyBox(s.data.add, "Command for the other machine"),
      );
      const d = el("details");
      d.append(
        el("summary", "", "On Windows, or to add it by hand"),
        P(
          "Add this one line to the file .ssh/authorized_keys of that user. For an administrator on Windows it is C:\\ProgramData\\ssh\\administrators_authorized_keys.",
        ),
        copyBox(s.data.line, "Line to add"),
      );
      b.append(
        d,
        P("The line allows a login with this key and nothing more: no tunnels, no agent."),
        P("2. Then connect:"),
      );
    } else if (m.access === "folders") {
      const w = el("label", "mf"),
        ta = document.createElement("textarea");
      ta.rows = 3;
      ta.placeholder = "/home/me/project";
      ta.spellcheck = false;
      w.append(el("span", "", "1. Folders on that machine, one per line (Linux)"), ta);
      const place = el("div");
      const mk = btn("Show the setup lines", "", async () => {
        err.textContent = "";
        place.textContent = "";
        const s = await X.call("setup", { mid, folders: ta.value });
        if (s.error) return (err.textContent = s.error);
        place.append(
          P(
            "2. Run this once on that machine, as an admin. It makes the new user " +
              cleanText(m.user, 40) +
              ", which can only see these folders and cannot run anything. It stops by itself if something does not fit:",
          ),
          copyBox(s.data.script, "Setup lines for the other machine"),
          P(
            "Files in these folders can be changed through this login. If you later run a changed script there, it runs with your rights.",
          ),
        );
      });
      b.append(
        P(
          "A normal login always reaches everything its user can. That is why this uses a separate user that the other machine locks into your folders.",
        ),
        w,
        mk,
        place,
        P("3. Then connect. Chilli first checks that the limit really holds."),
      );
    } else
      b.append(
        P(
          "ssh connects with your own settings and keys. If it needs a passphrase or password, Chilli shows ssh's question and does not save the answer.",
        ),
      );
    b.append(err, out);
    const go = btn("Connect", "pri", async () => {
      err.textContent = "";
      out.textContent = "";
      go.disabled = true;
      go.textContent = "Connecting…";
      const o = await X.call("check", { mid });
      go.disabled = false;
      go.textContent = "Connect";
      if (!out.isConnected) return;
      if (o.error) {
        if (o.kind === "changed") return changed(mid, o.error);
        err.textContent = o.error;
        return;
      }
      const n = X.get(mid) || m;
      result(out, n, o.data);
      out.prepend(el("div", "mok", "Connected."));
      f.textContent = "";
      f.append(btn("Machines", "", () => panel()));
      if (n.access !== "folders")
        f.append(
          btn("Files", "", () => {
            close();
            X.files(mid);
          }),
          btn("Open terminal", "pri", () => {
            close();
            X.terminal(mid);
          }),
        );
      else
        f.append(
          btn("Open files", "pri", () => {
            close();
            X.files(mid);
          }),
        );
    });
    const f = el("div", "mfoot");
    f.append(
      btn("Later", "", () => panel()),
      go,
    );
    b.append(f);
  }

  /* ---------- a changed identity: loud, no "continue anyway" ---------- */
  let loud = null;
  function changed(mid, text) {
    if (loud) return;
    const m = X.get(mid);
    if (!m) return;
    const name = cleanText(m.name, 60);
    loud = layer(
      "Stopped: " + name + " is not the machine you trusted",
      () => {
        loud = null;
      },
      "loud",
    );
    const b = loud.body;
    b.append(
      el(
        "div",
        "warn bad",
        "The machine at " +
          cleanText(m.address, 120) +
          " shows a different identity than before. Someone may be pretending to be it. Chilli stopped before sending anything.",
      ),
    );
    const fp = /SHA256:[A-Za-z0-9+/]{43}/.exec(text || "");
    if (fp) b.append(P("The new fingerprint:"), el("pre", "mfp", fp[0]));
    b.append(
      P(
        "The harmless reason: it was reinstalled, or another computer now has this address. If you know that is so, forget the old identity. The next connection then asks you to check the new fingerprint.",
      ),
    );
    const f = el("div", "mfoot");
    f.append(
      btn("Forget the old identity…", "danger", () =>
        choose(
          "Was " + name + " really reinstalled?",
          "If you are not sure, cancel and ask whoever runs it.",
          [
            ["Cancel", null],
            [
              "Yes, forget the old identity",
              "danger",
              async () => {
                const o = await X.call("forget", { mid });
                toast(o.error || "Forgotten. Connect again and compare the new fingerprint.", o.error ? "err" : "ok");
                loud && loud.shut();
              },
            ],
          ],
          true,
        ),
      ),
      btn("Keep it blocked", "pri", () => loud.shut()),
    );
    b.append(f);
    f.lastChild.focus();
  }

  /* ---------- questions from ssh ---------- */
  const asks = new Map(),
    later = [];
  let shown = null,
    typed = -1e9;
  document.addEventListener(
    "keydown",
    () => {
      typed = performance.now();
    },
    true,
  );
  // one question at a time, and it takes the keyboard only when nobody has typed for a moment: words meant for a terminal or for
  // another machine's question never land in this one
  function settle(w, n) {
    const TYPING_PAUSE_MS = 700;
    if (!w.isConnected) return;
    if (performance.now() - typed > TYPING_PAUSE_MS) {
      if (document.activeElement === w || !w.contains(document.activeElement)) n.focus();
      return;
    }
    if (!w.contains(document.activeElement)) w.focus();
    setTimeout(() => settle(w, n), 150);
  }
  function askNext() {
    shown = null;
    const o = later.shift();
    if (o) askQ(o);
  }
  function askQ(o) {
    if (shown) {
      later.push(o);
      return;
    }
    const name = cleanText(o.name, 60),
      answer = v => {
        if (!asks.has(o.rid)) return;
        asks.delete(o.rid);
        X.send("answer", { rid: o.rid, text: v });
        w.shut();
      };
    const w = layer(
      o.kind === "host"
        ? "First contact with " + name
        : o.kind === "key"
          ? "Unlock " + name
          : "ssh asks something for " + name,
      () => {
        if (asks.has(o.rid)) {
          asks.delete(o.rid);
          X.send("answer", { rid: o.rid });
        }
        askNext();
      },
    );
    shown = w;
    w.tabIndex = -1;
    w.style.outline = "none";
    w.focus();
    asks.set(o.rid, w);
    const b = w.body,
      f = el("div", "mfoot");
    if (o.kind === "host") {
      const t = { ED25519: "ed25519", ECDSA: "ecdsa", RSA: "rsa" }[o.keyType] || "ed25519";
      b.append(
        P(
          "Chilli has never talked to " +
            cleanText(o.address, 120) +
            ". Every machine has its own fingerprint. This one says:",
        ),
        el("pre", "mfp", cleanText(o.fingerprint, 60)),
      );
      if (o.text) b.append(P("ssh says: " + cleanText(o.text, 300)));
      b.append(
        P("To be sure it is really yours, run this on that machine and compare:"),
        copyBox("ssh-keygen -lf /etc/ssh/ssh_host_" + t + "_key.pub", "Command to show the fingerprint"),
        P(
          "If you trust it without comparing, you trust whoever answered. From now on Chilli stops if it ever changes.",
        ),
      );
      f.append(
        btn("Cancel", "", () => w.shut()),
        btn("It matches, trust it", "pri", () => answer("trust")),
      );
      b.append(f);
      settle(w, f.firstChild);
      return;
    }
    const i = field(o.kind === "key" ? "Passphrase" : "Answer", "", "password"),
      e = el("div", "err", o.retry ? "That passphrase was not right. Try again." : "");
    e.setAttribute("role", "alert");
    b.append(
      o.kind === "key"
        ? P(
            "Type the passphrase you chose for this machine's key. Chilli keeps it in memory until you close it or press Lock.",
          )
        : el("div", "warn", "This text comes from ssh or from the other machine: " + cleanText(o.text, 300)),
      o.kind === "key" ? "" : P("Only answer if you expected it. Chilli does not save it."),
      i,
      e,
    );
    const go = btn(o.kind === "key" ? "Unlock" : "Send", "pri", () => {
      const v = i.input.value;
      i.input.value = "";
      answer(v);
    });
    i.input.onkeydown = ev => {
      if (ev.key === "Enter") {
        ev.preventDefault();
        go.click();
      }
    };
    f.append(
      btn("Cancel", "", () => w.shut()),
      go,
    );
    b.append(f);
    settle(w, i.input);
  }
  function askGone(rid) {
    const l = later.findIndex(o => o.rid === rid);
    if (l >= 0) later.splice(l, 1);
    const w = asks.get(rid);
    if (w) {
      asks.delete(rid); // stays open: the rest of a passphrase being typed must not land in a terminal
      w.body.textContent = "";
      w.body.append(P("The connection ended before you answered. Connect again when you are ready."));
      const f = el("div", "mfoot"),
        b = btn("Close", "pri", () => w.shut());
      f.append(b);
      w.body.append(f);
      w.tabIndex = -1;
      w.focus();
    }
  }
  window.MachUI = { panel, changed, ask: askQ, askGone, close };
})();
