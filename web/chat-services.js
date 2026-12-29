/* The forms for the user's own AI services and web search, shown inside the settings of the chat (chat.js). The window saves
   them (app/ChatServicesHost.cs) and never sends a saved key back. Every text of a service is shown with textContent. */
(function () {
  "use strict";
  const C = window.ChatCore;
  let rid = 0,
    open = null; // { kind, id, node, wait, problem } of the form on the screen

  const el = (tag, cls, text) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text != null) e.textContent = text;
    return e;
  };
  const trusted = e => !!e && e.isTrusted;
  function button(text, action, cls) {
    const b = el("button", cls || "pill", text);
    b.type = "button";
    b.onclick = e => trusted(e) && action();
    return b;
  }
  function input(id, value, more) {
    const i = el("input");
    i.id = "chs-" + id;
    i.type = "text";
    i.spellcheck = false;
    i.autocomplete = "off";
    i.value = value || "";
    return Object.assign(i, more);
  }
  function field(name, control, note) {
    const row = el("div", "chfield"),
      label = el("label", "", name);
    label.htmlFor = control.id;
    row.append(label, control);
    if (note) {
      const small = el("small", "", note);
      small.id = control.id + "Note";
      control.setAttribute("aria-describedby", small.id);
      row.append(small);
    }
    return row;
  }
  const ask = (op, more) => J({ t: "localChat", op, rid: ++rid, ...more });
  const key = (id, saved) =>
    input(id, "", {
      type: "password",
      maxLength: 4096,
      placeholder: saved ? "Saved. Type to replace it" : "Paste the key",
    });

  function say(code, detail) {
    open.problem.textContent = code ? C.problemText(code) + C.saidText(detail) : "";
    open.problem.hidden = !code;
  }
  function wait(on, text) {
    open.wait = on;
    for (const b of open.node.querySelectorAll("button.chdo")) b.disabled = on;
    open.state.textContent = on ? text : "";
  }

  // host: { back(result) }. s: the service to change, null = a new one
  function service(s, host) {
    const name = input("name", s && s.name, { maxLength: 40, placeholder: "For example: OpenRouter" }),
      url = input("url", s && s.url, { maxLength: 500, placeholder: "https://api.example.com/v1" }),
      secret = key("key", s && s.hasKey),
      models = el("textarea"),
      pick = el("select"),
      node = el("div");
    models.id = "chs-models";
    models.rows = 3;
    models.spellcheck = false;
    models.value = ((s && s.models) || []).join("\n");
    pick.id = "chs-pick";
    const picker = field("Models it offers", pick, "Choose one to add it above.");
    picker.hidden = true;
    pick.onchange = e => {
      if (!trusted(e) || !pick.value) return;
      models.value = C.lines([models.value, pick.value].join("\n")).join("\n");
      pick.value = "";
    };
    const given = () => ({
      id: s ? s.id : "",
      name: name.value,
      url: url.value,
      key: secret.value,
      models: C.lines(models.value),
    });
    const list = button(
      "Show its models",
      () => {
        say("");
        wait(true, "Asking the service…");
        ask("serviceModels", given());
      },
      "pill chdo",
    );
    const save = button(
      "Save",
      () => {
        say("");
        wait(true, "Saving…");
        ask("serviceSave", given());
      },
      "pill go chdo",
    );
    const acts = el("div", "chbuttons");
    acts.append(
      save,
      button("Cancel", () => host.back()),
    );
    if (s)
      acts.append(
        button("Delete…", () =>
          showDialog(
            "Delete " + cleanText(s.name, 40) + "?",
            [
              el(
                "p",
                "",
                "Its key is deleted from this computer. Chats that used it stay, and you choose another model there.",
              ),
            ],
            [
              ["Cancel", ""],
              ["Delete service", "danger"],
            ],
            0,
            i => i === 1 && ask("serviceDelete", { id: s.id }),
          ),
        ),
      );
    const more = el("div", "chbuttons");
    more.append(list);
    node.append(
      el(
        "p",
        "chnote",
        "Any service with an OpenAI-compatible address, also a program such as Ollama on this computer. What it costs is between you and the service.",
      ),
      field("Name", name),
      field("Address", url, "https, or http for this computer and your own network."),
      field(
        "Key",
        secret,
        "Kept sealed for your user account on this computer. Leave it empty if the service needs none.",
      ),
      field("Models", models, "The names as the service writes them, one on each line."),
      more,
      picker,
    );
    return shown("service", s ? s.id : "", node, acts, host, { pick, picker });
  }

  function web(w, host) {
    const which = el("select"),
      node = el("div"),
      rest = el("div");
    which.id = "chs-provider";
    for (const p of C.SEARCHES) {
      const o = el("option", "", p.name);
      o.value = p.id;
      which.append(o);
    }
    which.value = w.provider || "free";
    let secret, url;
    const draw = () => {
      const p = C.SEARCHES.find(x => x.id === which.value);
      rest.textContent = "";
      secret = url = null;
      if (p.free) rest.append(el("p", "chnote", p.note));
      else if (p.key) rest.append(field("Key", (secret = key("webkey", w[p.id])), p.note));
      else
        rest.append(
          field(
            "Address",
            (url = input("weburl", w.url, { maxLength: 500, placeholder: "http://localhost:8888" })),
            p.note,
          ),
        );
    };
    which.onchange = draw;
    draw();
    const always = el("input"),
      line = el("label", "chalways");
    always.type = "checkbox";
    always.id = "chs-always";
    always.checked = !!w.always;
    line.append(always, el("span", "", "Start new chats with web search on"));
    const acts = el("div", "chbuttons");
    acts.append(
      button(
        "Save",
        () => {
          say("");
          wait(true, "Saving…");
          ask("webSave", {
            provider: which.value,
            key: secret ? secret.value : "",
            url: url ? url.value : "",
            always: always.checked,
          });
        },
        "pill go chdo",
      ),
      button("Cancel", () => host.back()),
    );
    if (w.provider)
      acts.append(
        button(w.provider === "free" && !w.tavily && !w.brave ? "Remove search" : "Remove search and keys", () =>
          ask("webSave", { provider: "" }),
        ),
      );
    node.append(
      el(
        "p",
        "chnote",
        "Used only in chats where the globe is on. Your question and a few words from the chat go there, never its files. Chilli then opens up to 3 of the pages found.",
      ),
      field("Search with", which),
      rest,
      line,
    );
    return shown("web", "", node, acts, host, {});
  }

  function shown(kind, id, node, acts, host, more) {
    const problem = el("p", "chproblem"),
      state = el("p", "chnote");
    problem.setAttribute("role", "alert");
    problem.hidden = true;
    state.setAttribute("role", "status");
    node.append(problem, state, acts);
    open = { kind, id, node, host, problem, state, wait: false, ...more };
    return node;
  }

  function message(o) {
    if (!open || !open.node.isConnected || o.rid !== rid) return;
    wait(false);
    if (o.problem) return say(o.problem, o.detail);
    if (o.op !== "serviceModels") return open.host.back({ op: o.op, id: String(o.id || "") });
    const { pick, picker } = open;
    pick.textContent = "";
    for (const name of ["", ...o.models]) {
      const x = el("option", "", name ? cleanText(name, 200) : o.models.length + " models. Choose one");
      x.value = name;
      pick.append(x);
    }
    picker.hidden = false;
    pick.focus();
  }

  window.ChatForms = { service, web, message };
})();
