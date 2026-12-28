/* The box in which the user pastes keys that a session prepared (chilli-cli keys setup; checks: app/VaultSetup.cs). Everything
   but the key is filled in. Loaded by vault-ask.js on first use. What the session chose is shown, always with textContent. */
(function () {
  "use strict";
  const C = VaultCore,
    CLICK_GUARD_MS = 700,
    KEY_GUARD_MS = 1500, // Tab, Tab, Enter meant for a shell: a button takes a key only after a pause
    CLOSE_MS = 900; // long enough to read that it worked
  const { el } = C;
  const css = el("style");
  css.textContent = `#cfm .cfb.vs{width:min(520px,94vw);max-height:90vh;overflow:auto;outline:0}
.vs .vsi{border-top:1px solid var(--line);padding:12px 0}.vs small{display:block;color:var(--muted);overflow-wrap:anywhere}
.vs .vgoes{margin:8px 0;overflow-wrap:anywhere}.vs .vgoes b{display:block;font-size:16px}.vs .vgoes:empty{display:none}
.vs label.vf{display:block;margin:8px 0;font-size:12px;color:var(--muted)}
.vs .vf input,.vs .vf select{display:block;width:100%;box-sizing:border-box;margin-top:4px;height:34px;padding:0 10px;background:var(--bg);color:var(--fg);border:1px solid var(--line2);border-radius:6px;font:inherit;font-size:13px}
.vs .vf input:focus-visible,.vs .vf select:focus-visible{outline:2px solid var(--accent);outline-offset:1px}
.vs summary{cursor:pointer;font-size:12px;color:var(--muted);margin-top:8px}.vs .vchk{display:flex;gap:8px;align-items:flex-start;margin:8px 0;font-size:13px}
.vs .vres{font-size:13px;margin-top:8px}.vs .vres:empty{display:none}.vs .vres.good{color:var(--ok)}.vs .vres.bad{color:var(--bad)}.vs .cfr{flex-wrap:wrap}`;
  document.head.appendChild(css);
  let open = null; // {id, message(o)}

  function input(label, value, fn, secret, hint) {
    const w = el("label", "vf", label),
      i = el("input");
    i.type = secret ? "password" : "text";
    i.autocomplete = secret ? "new-password" : "off";
    i.spellcheck = false;
    i.value = value;
    i.placeholder = hint || "";
    i.setAttribute("aria-label", label);
    i.oninput = () => fn(i.value);
    w.append(i);
    w.field = i;
    return w;
  }

  // one key: what it is, where it goes, the field for it
  function part(i, many) {
    const box = el("section", "vsi"),
      d = { value: "", url: i.address, user: i.user, run: i.run, all: !i.folder },
      goes = el("div", "vgoes"),
      result = el("div", "vres"),
      title = i.label || i.name;
    if (many) box.append(el("b", "", C.plain(title)));
    if (i.label) box.append(el("small", "", C.plain(i.name)));
    const route = () => C.goesTo(goes, d.url);
    route();
    box.append(goes);
    if (i.label || !i.note) box.append(el("small", "", i.where));
    if (i.note) box.append(el("small", "", 'The session says: "' + C.plain(i.note) + '"'));
    if (i.replace)
      box.append(
        el("small", "", "It replaces the saved key for " + (i.folder ? C.plain(i.folder) : "all projects") + "."),
      );
    if (i.replace && i.user) box.append(el("small", "", "User name: " + C.plain(i.user)));
    else if (i.login) box.append(input("User name", d.user, v => (d.user = v)));
    const key = input(i.login ? "Password" : "Key", "", v => (d.value = v), true, "Paste it here");
    box.append(key);
    // what the session chose beyond the usual is never hidden under More
    if (i.header) box.append(el("small", "", "It is sent in the header " + C.plain(i.header) + "."));
    if (i.test)
      box.append(
        el(
          "small",
          "",
          "The session chose this request to test the key: GET " + C.plain(d.url.replace(/\/$/, "") + i.test),
        ),
      );
    if (i.run) box.append(el("small", "", "Commands may use it. A command that gets it can read it."));
    if (!i.replace) {
      const more = el("details"),
        project = el("label", "vf", "Project"),
        choose = el("select"),
        check = el("label", "vchk"),
        run = el("input");
      for (const [v, text] of [
        ["", C.plain(i.folder)],
        ["all", "All projects"],
      ]) {
        const o = el("option", "", text);
        o.value = v;
        choose.append(o);
      }
      choose.onchange = () => (d.all = choose.value === "all");
      choose.setAttribute("aria-label", "Project");
      project.append(choose);
      run.type = "checkbox";
      run.checked = d.run;
      run.onchange = () => (d.run = run.checked);
      check.append(run, el("span", "", "Commands may use it, for tests and scripts. The command itself can read it."));
      more.append(
        el("summary", "", "More"),
        input(
          "Address",
          d.url,
          v => {
            d.url = v;
            route();
          },
          false,
          i.example,
        ),
        project,
        check,
      );
      box.append(more);
    }
    result.setAttribute("role", "status");
    box.append(result);
    return { box, d, i, field: key.field, result };
  }

  function show(a, ctx) {
    const parts = a.items.map(i => part(i, a.items.length > 1)),
      back = el("div", "cfm"),
      box = el("div", "cfb vs"),
      one = a.items.length === 1 ? a.items[0] : null,
      title = el(
        "h4",
        "",
        one
          ? (one.replace ? "Paste a new key for " : "Paste your key for ") + C.plain(one.label || one.name)
          : "Paste your keys",
      ),
      note = el("p", "", ""),
      row = el("div", "cfr"),
      t = byId[a.by];
    back.id = "cfm";
    title.id = "vsTitle";
    box.tabIndex = -1;
    box.setAttribute("role", "dialog");
    box.setAttribute("aria-modal", "true");
    box.setAttribute("aria-labelledby", "vsTitle");
    note.setAttribute("role", "alert");
    // the session chooses its own title: quoted and short, so it does not read as part of this sentence
    const who = t ? ', named "' + C.plain(String(tabTitle(t)).slice(0, 40)) + '",' : "";
    box.append(
      title,
      el("p", "", "Session " + a.by + who + " filled this in. It does not see the key. Check where the key goes."),
      ...parts.map(p => p.box),
      note,
      row,
    );
    let from = performance.now(),
      tabAt = from,
      busy = false,
      saved = false;
    const awake = () => (from = performance.now()); // the click that brings the window to the front is no answer
    // another dialog can take the place of this one: then it is closed, not forgotten
    const gone = new MutationObserver(() => back.isConnected || end());
    const end = () => {
      gone.disconnect();
      document.removeEventListener("keydown", onKey, true);
      removeEventListener("focus", awake);
      back.remove();
      if (open && open.id === a.id) open = null;
      J({ t: "vault", op: "setupClosed", id: a.id });
      termFocus();
    };
    const no = el("button", "pill", "Not now"),
      save = el("button", "pill go", "Save and test");
    no.onclick = end;
    save.onclick = e => {
      if (busy || !e.isTrusted || performance.now() - from < CLICK_GUARD_MS) return;
      if (e.detail === 0 && performance.now() - tabAt < KEY_GUARD_MS) return; // pressed with a key
      const strange = parts.find(p => p.d.url.trim() && !C.serverOf(p.d.url.trim()));
      if (strange) return say("url", strange);
      const empty = saved ? null : parts.find(p => !p.d.value.trim() || (p.i.login && !p.d.user.trim()));
      if (empty) {
        say(empty.d.value.trim() ? "user" : "value", empty);
        return;
      }
      busy = save.disabled = true;
      note.textContent = "";
      for (const p of parts) result(p, "", "Saving…");
      J({ t: "vault", op: "setupSave", id: a.id, items: parts.map(p => p.d) });
    };
    const result = (p, cls, text) => {
      p.result.className = "vres " + cls;
      p.result.textContent = text;
    };
    const say = (why, p) => {
      for (const x of parts) result(x, "", "");
      const text = C.problemText(why);
      if (p) {
        result(p, "bad", text);
        if (p.field) p.field.focus();
      } else note.textContent = text;
    };
    const onKey = e => {
      if (e.key === "Escape") {
        e.preventDefault();
        e.stopPropagation();
        end();
      } else if (e.key === "Tab") {
        e.preventDefault();
        tabAt = performance.now();
        const stops = [...box.querySelectorAll("input,select,summary,button")].filter(
            x => !x.disabled && x.getClientRects().length,
          ),
          i = stops.indexOf(document.activeElement),
          n = stops.length;
        stops[e.shiftKey ? (i <= 0 ? n - 1 : i - 1) : (i + 1) % n].focus();
      } else e.stopPropagation(); // no shortcut of the window and no shell gets what is typed here
    };
    row.append(no, save);
    back.append(box);
    document.body.appendChild(back);
    gone.observe(document.body, { childList: true });
    document.addEventListener("keydown", onKey, true);
    addEventListener("focus", awake);
    setTimeout(() => (parts[0].field || box).focus({ preventScroll: true }), 0);
    open = {
      id: a.id,
      message(o) {
        if (o.why) {
          busy = save.disabled = false;
          return say(o.why, /^[a-z]+$/.test(o.why) && o.why !== "unsaved" ? parts[o.at] : null);
        }
        if (!o.states) {
          saved = true;
          no.textContent = "Close";
          for (const p of parts) {
            p.d.value = "";
            if (p.field) {
              p.field.value = "";
              p.field.placeholder = "Saved. Paste another one to replace it";
            }
            result(p, "", p.d.url ? "Saved. Testing…" : "Saved.");
          }
          return;
        }
        busy = save.disabled = false;
        let good = true;
        parts.forEach((p, n) => {
          const s = C.stateOf(o.states[n]);
          if (!s.good) good = false;
          result(p, s.good ? "good" : "bad", "Saved. " + s.long);
        });
        if (good)
          setTimeout(() => {
            if (!back.isConnected) return;
            end();
            toast(parts.length === 1 ? "Key saved. The session can go on." : "Keys saved. The session can go on.");
          }, CLOSE_MS);
      },
    };
    if (t && !document.hasFocus() && window.notify) notify("ask", t, "waits for you to paste a key");
    return { ok: true, data: { shown: true } };
  }

  window.VaultSetup = {
    show,
    message(o) {
      if (open && open.id === o.id) open.message(o);
    },
  };
})();
