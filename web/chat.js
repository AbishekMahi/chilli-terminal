/* The chat with the built-in model: a page over the sessions, like Home. Loaded on first use by local-boot.js, after models.js.
   Texts and rules: chat-core.js. Window side: app/ChatHost.cs, which keeps the chats and asks the engine. The text of the model
   is not trusted: Markdown goes through DOMPurify, without pictures, forms or styles. */
(function () {
  "use strict";
  const C = window.ChatCore,
    M = window.ModelsCore;
  P.send = '<path d="M12 19V5M6 11l6-6 6 6"/>';
  P.stop = '<rect x="7" y="7" width="10" height="10" rx="1.5"/>';
  const DRAW_MS = 80,
    NEAR_END = 60, // pixels: closer to the end the page follows the answer
    NARROW_PX = 760,
    TALLEST = 220;
  // these act on the session under this page
  const BELOW = new Set(["find", "copy", "paste", "richInput", "voice", "splitRight", "splitDown"]);

  const el = (tag, cls, text) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text != null) e.textContent = text;
    return e;
  };
  const button = (text, action, cls, title) => {
    const b = el("button", cls || "pill", text);
    b.type = "button";
    b.onclick = action;
    if (title) b.title = title;
    return b;
  };
  const iconButton = (icon, name, action, cls) => {
    const b = button(null, action, "ib" + (cls ? " " + cls : ""), name);
    b.innerHTML = svg(icon);
    b.setAttribute("aria-label", name);
    return b;
  };
  const send = (op, more) => J({ t: "localChat", op, ...more });
  // only a real click or key of the user may ask, delete or change something, never a script or an agent
  const trusted = e => !!e && e.isTrusted;

  let box = null, // the page, kept while Chilli runs
    parts = null, // its elements
    st = null, // the last chatState
    chat = null, // the chat on the screen, null = a new one
    wanted = "", // the id of the chat asked for
    live = null, // { id, text, thought, read, node, timer } while an answer is written
    asked = "", // a question the window has not taken yet
    settingsOpen = false,
    settingsTimer = 0;

  const isOpen = () => !!box && box.classList.contains("on");
  const busy = () => !!asked || !!live || !!(st && st.busy);
  const narrow = () => box.clientWidth < NARROW_PX;

  /* ---------- the text of the model ---------- */
  // A list of what is allowed. A <label>, for example, would press any button of Chilli that it names
  const TAGS = (
      "p br hr h1 h2 h3 h4 h5 h6 ul ol li strong em b i del s sup sub code pre blockquote " +
      "table thead tbody tr th td a"
    ).split(" "),
    ATTRIBUTES = ["href", "class", "start", "align"];
  function plain(text) {
    const d = el("div", "md-body chplain");
    d.textContent = text;
    return d;
  }
  function markdown(text) {
    if (!window.DOMPurify || !window.marked) return plain(text);
    const d = el("div", "md-body");
    try {
      d.innerHTML = DOMPurify.sanitize(marked.parse(text), {
        ALLOWED_TAGS: TAGS,
        ALLOWED_ATTR: ATTRIBUTES,
        ALLOW_DATA_ATTR: false,
        ALLOW_ARIA_ATTR: false,
      });
    } catch (e) {
      return plain(text); // nested too deep for the reader
    }
    // the model cannot borrow the look of Chilli's own buttons and dialogs
    for (const e of d.querySelectorAll("[class]")) {
      const l = /(?:^|\s)(language-[\w+-]+)/.exec(e.className);
      e.className = l ? l[1] : "";
    }
    for (const a of d.querySelectorAll("a")) {
      const h = a.getAttribute("href") || "",
        kind = /^https?:/i.test(h) ? linkCheck(h, a.textContent).kind : "no";
      // a path, a mark or a strange address leads nowhere here. A click on the others: pageLink in links.js
      if (kind !== "web" && kind !== "local") a.removeAttribute("href");
      else {
        a.target = "_blank";
        a.rel = "noreferrer";
        a.title = linkTip(h);
      }
    }
    return d;
  }
  // colours and a copy button, once the answer is complete
  function finish(d) {
    for (const pre of d.querySelectorAll("pre")) {
      const code = pre.querySelector("code") || pre,
        text = code.textContent,
        wrap = el("div", "chcode");
      pre.replaceWith(wrap);
      wrap.append(
        pre,
        iconButton("copy", "Copy this code", () => copy(text), "chcopy"),
      );
    }
    hlLib()
      .then(() => {
        for (const c of d.querySelectorAll("pre code")) {
          const m = /language-([\w+-]+)/.exec(c.className),
            l = m && (LANG[m[1]] || m[1]);
          if (l && hljs.getLanguage(l))
            c.innerHTML = hljs.highlight(c.textContent, { language: l, ignoreIllegals: true }).value;
        }
      })
      .catch(() => {}); // plain text is fine too
  }
  function copy(text) {
    J({ t: "copy", text });
    toast("Copied", "ok");
  }

  /* ---------- the conversation ---------- */
  function thoughtPart(text, open) {
    const d = el("details", "chthought");
    d.open = !!open;
    d.append(el("summary", "", "Thoughts"), el("div", "", text));
    return d;
  }
  function messageNode(m, last) {
    const row = el("article", "chmsg " + (m.role === "user" ? "chuser" : "chmodel"));
    row.setAttribute("aria-label", m.role === "user" ? "You" : "Model");
    if (m.role === "user") {
      row.append(el("div", "chsaid", m.text));
      return row;
    }
    if (m.thought) row.append(thoughtPart(m.thought));
    const d = markdown(m.text);
    if (m.text) row.append(d);
    finish(d);
    const note = C.endText(m.end);
    if (note) row.append(el("p", "chnote", note));
    const acts = el("div", "chacts");
    if (m.text) acts.append(iconButton("copy", "Copy the answer", () => copy(m.text)));
    if (last) {
      acts.append(iconButton("refresh", "Answer again", e => again(e)));
      const facts = C.facts(m, st && st.model && st.model.context);
      if (facts) acts.append(el("small", "", facts));
    } else if (m.model) acts.append(el("small", "", cleanText(m.model, 80)));
    row.append(acts);
    return row;
  }
  // a message is built again only when it changed: a long chat stays quick
  function drawMessages() {
    const list = parts.list,
      messages = chat ? chat.messages : [],
      lastAnswer = live ? -1 : messages.length - 1;
    const want = [];
    messages.forEach((m, i) => {
      if (i && i === chat.from)
        want.push(["from", () => el("p", "chcut", "The model no longer sees the messages above.")]);
      const last = i === lastAnswer,
        context = last && st && st.model ? st.model.context : 0;
      want.push([
        [i, m.role, m.end, last, context, m.used, m.text.length, m.text].join("|"),
        () => messageNode(m, last),
      ]);
    });
    const old = new Map([...list.children].map(n => [n.chKey, n]));
    let at = list.firstChild;
    for (const [key, build] of want) {
      let node = old.get(key);
      if (node) old.delete(key);
      else {
        node = build();
        node.chKey = key;
      }
      if (node === at) at = at.nextSibling;
      else list.insertBefore(node, at);
    }
    for (const n of old.values()) if (!live || n !== live.node) n.remove();
    if (live && live.id === (chat && chat.id)) list.append(live.node);
    parts.empty.hidden = !!want.length || !!live;
  }
  const atEnd = () => {
    const s = parts.scroll;
    return s.scrollHeight - s.scrollTop - s.clientHeight < NEAR_END;
  };
  const toEnd = () => (parts.scroll.scrollTop = parts.scroll.scrollHeight);
  // messages out of view have a guessed height until they are drawn: the end moves once more
  function openAtEnd() {
    toEnd();
    requestAnimationFrame(() => {
      toEnd();
      requestAnimationFrame(toEnd);
    });
  }

  /* ---------- an answer while it is written ---------- */
  function startLive(id, from) {
    const node = el("article", "chmsg chmodel chlive");
    node.setAttribute("aria-label", "Model");
    live = { id, text: from.text || "", thought: from.thought || "", read: -1, node, timer: 0 };
    drawLive();
  }
  function endLive() {
    if (!live) return;
    clearTimeout(live.timer);
    live.node.remove();
    live = null;
  }
  function drawLive() {
    live.timer = 0;
    const start = performance.now(),
      follow = atEnd(),
      before = live.node.querySelector(".chthought"),
      open = before ? before.open : false;
    live.node.textContent = "";
    if (live.thought) live.node.append(thoughtPart(live.thought, open));
    if (live.text) live.node.append(markdown(live.text));
    else {
      const wait = el("p", "chwait", live.thought ? "Thinking…" : C.waitText(live.read));
      wait.setAttribute("role", "status");
      live.node.append(wait);
    }
    if (follow) toEnd();
    live.cost = performance.now() - start;
  }
  function onPart(o) {
    if (!live || o.id !== live.id) return;
    live.text += o.text;
    live.thought += o.thought;
    live.read = +o.read;
    // a long answer takes longer to draw: it never takes more than a quarter of the time
    if (!live.timer) live.timer = setTimeout(drawLive, Math.max(DRAW_MS, (live.cost || 0) * 3));
  }

  /* ---------- asking ---------- */
  function ask(e) {
    const text = parts.input.value.trim();
    if (!trusted(e) || !text) return;
    if (busy()) return problem("busy");
    if (!st || !st.model) return problem("model");
    if (text.length > C.MAX_MESSAGE) return problem("message");
    problem("");
    asked = parts.input.value;
    saveSettings();
    send("send", { id: chat ? chat.id : "", text, settings: st.settings });
    drawBar();
  }
  function again(e) {
    if (!trusted(e) || !chat) return;
    if (busy()) return problem("busy");
    problem("");
    saveSettings();
    send("again", { id: chat.id, settings: st.settings });
  }
  function problem(code) {
    const p = parts.problem;
    p.textContent = "";
    p.hidden = !code;
    if (!code) return;
    p.append(el("span", "", C.problemText(code, M.problemText)));
    if (code === "model") p.append(button("Choose a model", () => pickModel()));
    if (code === "long") p.append(button("Settings", () => showSettings(true)));
  }
  function grow() {
    const i = parts.input;
    i.style.height = "auto";
    i.style.height = Math.min(TALLEST, i.scrollHeight + 2) + "px";
  }

  /* ---------- the bar on top and the button to send ---------- */
  function drawBar() {
    const m = st && st.model;
    parts.title.textContent = chat ? cleanText(chat.title, 80) : "New chat";
    parts.model.firstChild.textContent = m ? cleanText(m.label, 80) : st ? "Choose a model" : "Loading…";
    parts.model.title = m ? cleanText(m.label, 200) + ". Click to switch the model." : "Choose the model that answers";
    const writing = busy();
    parts.go.hidden = writing;
    parts.stop.hidden = !writing;
    parts.none.hidden = !st || !!m;
  }
  const pickModel = () => ModelsUI.menu(parts.model);

  /* ---------- the list of chats ---------- */
  function drawList() {
    const list = parts.chats,
      rows = (st && st.chats) || [],
      now = Date.now(),
      focused = list.contains(document.activeElement) ? document.activeElement.dataset.id : "";
    list.textContent = "";
    let group = "";
    for (const c of rows) {
      const g = C.groupOf(c.changed, now);
      if (g !== group) list.append(el("h3", "", (group = g)));
      const row = el("div", "chrow" + (chat && chat.id === c.id ? " on" : "")),
        title = cleanText(c.title, 80),
        open = button(title, () => openChat(c.id), "chopen", title);
      open.dataset.id = c.id;
      if (chat && chat.id === c.id) open.setAttribute("aria-current", "true");
      row.append(
        open,
        iconButton("edit", "Rename " + title, () => rename(c), "chsmall"),
        iconButton("trash", "Delete " + title, e => remove(e, c), "chsmall"),
      );
      list.append(row);
    }
    if (st && !rows.length) list.append(el("p", "chnote", "Your chats appear here. They stay on this computer."));
    const to = focused && list.querySelector('[data-id="' + focused + '"]');
    if (to) to.focus();
  }
  function openChat(id) {
    wanted = id;
    if (narrow()) box.classList.remove("chlisted");
    problem("");
    send("open", { id });
  }
  function newChat() {
    wanted = "";
    chat = null;
    if (live) endLive(); // it goes on in its chat; opened again, the window sends what it has
    if (narrow()) box.classList.remove("chlisted");
    problem("");
    drawAll();
    parts.input.focus();
  }
  function rename(c) {
    const input = el("input", "chname");
    input.type = "text";
    input.maxLength = 80;
    input.value = c.title;
    input.setAttribute("aria-label", "Name of the chat");
    showDialog(
      "Rename chat",
      [input],
      [
        ["Cancel", ""],
        ["Rename", "go"],
      ],
      1,
      i => {
        if (i === 1 && input.value.trim()) send("rename", { id: c.id, text: input.value });
      },
    );
    input.focus();
    input.select();
  }
  function remove(e, c) {
    if (!trusted(e)) return;
    showDialog(
      "Delete this chat?",
      [el("p", "", "“" + cleanText(c.title, 80) + "” and its messages are deleted. This cannot be undone.")],
      [
        ["Cancel", ""],
        ["Delete chat", "danger"],
      ],
      0,
      i => {
        if (i !== 1) return;
        send("delete", { id: c.id });
        if (chat && chat.id === c.id) newChat();
      },
    );
  }

  /* ---------- settings ---------- */
  function change(key, value) {
    if (!st) return;
    st.settings = { ...st.settings, [key]: value };
    clearTimeout(settingsTimer);
    settingsTimer = setTimeout(saveSettings, 400); // typing is one change
  }
  function saveSettings() {
    if (!settingsTimer) return;
    clearTimeout(settingsTimer);
    settingsTimer = 0;
    send("settings", { settings: st.settings });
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
  function select(key, options, value) {
    const s = el("select");
    s.id = "ch-" + key;
    for (const o of options) {
      const x = el("option", "", o.text);
      x.value = o.value;
      x.disabled = !!o.off;
      s.append(x);
    }
    s.value = String(value);
    s.onchange = e => trusted(e) && change(key, typeof options[0].value === "number" ? +s.value : s.value);
    return s;
  }
  function numberInput(f, value) {
    const i = el("input");
    i.id = "ch-" + f.key;
    i.type = "text";
    i.inputMode = "decimal";
    i.placeholder = "Model's own";
    i.value = value == null ? "" : value;
    i.oninput = e => {
      const n = C.number(i.value, f);
      i.setAttribute("aria-invalid", n === undefined);
      if (n !== undefined && trusted(e)) change(f.key, n);
    };
    return i;
  }
  function drawSettings() {
    const p = parts.settings;
    p.hidden = !settingsOpen;
    if (!settingsOpen || !st) return;
    if (p.contains(document.activeElement) && p.children.length) return; // never under the user's hands
    const s = st.settings || {},
      m = st.model,
      more = p.querySelector("details[open]");
    p.textContent = "";
    const head = el("header");
    head.append(
      el("h2", "", "Chat settings"),
      iconButton("close", "Close settings", () => showSettings(false)),
    );
    const own = el("textarea");
    own.id = "ch-instructions";
    own.rows = 4;
    own.maxLength = 8000;
    own.placeholder = "For example: Answer in short sentences.";
    own.value = s.instructions || "";
    own.oninput = e => trusted(e) && change("instructions", own.value);
    const extra = el("details");
    extra.open = !!more;
    extra.append(el("summary", "", "More"), ...C.NUMBERS.map(f => field(f.name, numberInput(f, s[f.key]), f.tip)));
    p.append(
      head,
      el("p", "chnote", "For all chats, from the next message on."),
      field(
        "Thinking",
        select("thinking", C.THINKING, s.thinking || "auto"),
        m && m.thinks === false
          ? "This model does not think before it answers."
          : "The model thinks before it answers: better, but slower.",
      ),
      field(
        "Context size",
        select("context", C.sizeOptions(m, s.context || 0), s.context || 0),
        m && m.shared
          ? "Sessions use this model now, so a change waits until they are closed."
          : "How much text the model holds at a time. Smaller needs less memory. A change loads the model again.",
      ),
      field("Longest answer", select("longest", withValue(C.LONGEST, s.longest || 0), s.longest || 0)),
      field(
        "Creativity",
        numberInput({ key: "temperature", least: 0, most: 2, step: 0.1 }, s.temperature),
        "0 is exact, 0.7 is balanced, above 1 is playful.",
      ),
      field("Instructions", own, "The model reads this before every chat."),
      extra,
    );
    if (chat) {
      const line = el("div", "chid");
      line.append(
        el("small", "", "Id of this chat"),
        el("code", "", chat.id),
        iconButton("copy", "Copy the id", () => copy(chat.id)),
      );
      p.append(line);
    }
  }
  const withValue = (list, v) => (list.some(x => x.value === v) ? list : [...list, { value: v, text: v + " tokens" }]);
  function showSettings(on) {
    settingsOpen = on;
    if (!on) saveSettings();
    parts.gear.setAttribute("aria-expanded", on);
    drawSettings();
    if (on) {
      const first = parts.settings.querySelector("select");
      if (first) first.focus();
    } else parts.gear.focus();
  }

  function drawAll() {
    drawMessages();
    drawBar();
    drawList();
    drawSettings();
  }

  /* ---------- the page ---------- */
  function build() {
    box = el("div");
    box.id = "chat";
    box.setAttribute("role", "region");
    box.setAttribute("aria-label", "Chat with a local model");
    const side = el("aside"),
      main = el("section"),
      top = el("header"),
      foot = el("footer");
    parts = {
      chats: el("div", "chchats"),
      title: el("h1"),
      model: button(null, pickModel, "chmodelb"),
      gear: iconButton("gear", "Chat settings", () => showSettings(!settingsOpen)),
      scroll: el("div", "chscroll"),
      list: el("div", "chlist"),
      empty: el("div", "chempty"),
      none: el("div", "chnone"),
      problem: el("div", "chproblem"),
      input: el("textarea"),
      go: iconButton("send", "Send (Enter)", ask, "chgo"),
      stop: iconButton("stop", "Stop the answer", e => trusted(e) && send("stop"), "chstop"),
      settings: el("aside", "chsettings"),
    };
    side.className = "chside";
    side.append(button("New chat", newChat, "pill chnew"), parts.chats);
    parts.model.id = "chModel";
    parts.model.setAttribute("aria-haspopup", "menu");
    parts.model.append(el("span"), el("i", "", "▾"));
    parts.settings.setAttribute("aria-label", "Chat settings");
    top.append(
      iconButton("side", "Your chats", () => box.classList.toggle("chlisted"), "chtoggle"),
      parts.title,
      parts.model,
      parts.gear,
      iconButton("close", "Close the chat (Esc)", () => close()),
    );
    parts.empty.append(
      el("h2", "", "Ask the model on this computer"),
      el("p", "", "Nothing leaves your computer. This chat has no access to your files and runs no commands."),
    );
    parts.none.append(
      el("p", "", "You have no model chosen yet."),
      button("Choose a model", pickModel, "pill go"),
      button("Get a model…", () => localModels.models()),
    );
    parts.none.hidden = true;
    parts.empty.append(parts.none);
    parts.problem.setAttribute("role", "alert");
    parts.problem.hidden = true;
    parts.list.setAttribute("role", "log");
    parts.input.rows = 1;
    parts.input.placeholder = "Write a message";
    parts.input.setAttribute("aria-label", "Message to the model");
    parts.input.oninput = grow;
    parts.input.onkeydown = e => {
      if (e.key !== "Enter" || e.shiftKey || e.isComposing) return;
      e.preventDefault();
      ask(e);
    };
    parts.scroll.append(parts.empty, parts.list);
    const line = el("div", "chline");
    line.append(parts.input, parts.go, parts.stop);
    foot.append(parts.problem, line);
    main.append(top, parts.scroll, foot);
    box.append(side, main, parts.settings);
    $("#main").append(box);
    box.addEventListener("mousedown", e => e.stopPropagation()); // the terminal below would take the focus
    // dropped or pasted text belongs to the message, never to the session below
    for (const type of ["dragenter", "dragover", "dragleave", "drop"])
      box.addEventListener(type, e => {
        e.stopPropagation();
        const files = e.dataTransfer && e.dataTransfer.types.includes("Files");
        if (files || e.target !== parts.input) e.preventDefault();
        if (files && type === "dragover") e.dataTransfer.dropEffect = "none";
        if (files && type === "drop") toast("The chat cannot read files. Copy the text into the message.");
      });
    box.addEventListener("keydown", e => {
      const action = KEYMAP[combo(e)];
      if (action === "copy" || action === "paste") e.stopPropagation(); // the system does it in the field
    });
    const run0 = window.run;
    window.run = function (action) {
      if (isOpen()) {
        if (action === "closeTab") return $("#cfm") ? undefined : close(); // the page in front closes, not the session
        if (BELOW.has(action)) return;
      }
      return run0.apply(this, arguments);
    };
    document.addEventListener("keydown", onEscape, true);
    // coming back to the window focuses the terminal (app.js): never type into a session that is hidden under this page
    document.addEventListener("focusin", e => {
      if (isOpen() && termsEl.contains(e.target)) parts.input.focus();
    });
    // a session that ends below makes the next one active: the chat stays, or the rest of the message would go into that one
    let closing = false;
    const closeTab0 = window.closeTab;
    window.closeTab = function () {
      closing = true;
      try {
        return closeTab0.apply(this, arguments);
      } finally {
        closing = false;
      }
    };
    const activate0 = window.activate;
    window.activate = function (t) {
      if (t && !closing) close(true);
      return activate0.apply(this, arguments);
    };
  }
  function onEscape(e) {
    if (e.key !== "Escape" || !isOpen() || $("#cfm") || $("#pal.on") || $("#mdmenu") || $("#models")) return;
    if (e.target !== document.body && !box.contains(e.target)) return;
    e.preventDefault();
    e.stopPropagation();
    if (settingsOpen) return showSettings(false);
    if (narrow() && box.classList.contains("chlisted")) return void box.classList.remove("chlisted");
    close();
  }
  // opts.model: the id of a built-in model the user has just chosen
  function open(opts) {
    if (!box) {
      build();
      mdLibs().then(
        () => isOpen() && drawAgain(),
        () => {}, // the text is shown without formatting then
      );
    }
    if (window.startPage) startPage.close(true);
    box.classList.add("on");
    document.body.classList.toggle("starting", !tabs.length);
    send("list");
    if (chat || wanted) send("open", { id: chat ? chat.id : wanted });
    if (opts && opts.model && !(st && st.model && st.model.id === opts.model))
      J({ t: "models", op: "use", id: opts.model });
    drawAll();
    parts.input.focus();
  }
  function drawAgain() {
    parts.list.textContent = "";
    drawMessages();
    if (live) drawLive();
  }
  function close(quiet) {
    if (!isOpen()) return;
    saveSettings();
    box.classList.remove("on");
    document.body.classList.remove("starting");
    send("closed");
    if (live) endLive(); // opened again, the window sends what it has
    if (quiet) return;
    if (!tabs.length) return startPage.open();
    requestAnimationFrame(() => {
      fitAll();
      if (active) termFocus();
    });
  }

  /* ---------- messages of the window ---------- */
  function show(c) {
    chat = c;
    wanted = c.id;
  }
  function message(o) {
    if (!box) return;
    switch (o.t) {
      case "chatState":
        // a change that is not saved yet is newer than what the window has
        st = settingsTimer && st ? { ...o, settings: st.settings } : o;
        if (o.problem) problem(o.problem);
        if (chat) chat.title = (o.chats.find(c => c.id === chat.id) || chat).title;
        break;
      case "chatOne": {
        // the answer to a question, or a chat that was asked for; anything else came too late
        if (!asked && o.chat.id !== wanted) return;
        const other = !chat || chat.id !== o.chat.id;
        if (asked) {
          asked = "";
          parts.input.value = "";
          grow();
        }
        endLive();
        show(o.chat);
        if (o.live && isOpen()) startLive(o.chat.id, o.live);
        drawAll();
        if (other || o.live) openAtEnd();
        return;
      }
      case "chatPart":
        return onPart(o);
      case "chatEnd": {
        asked = "";
        if (st) st.busy = null;
        const here = chat && chat.id === o.id,
          follow = atEnd();
        if (live && live.id === o.id) endLive();
        if (here && o.chat) show(o.chat);
        drawAll();
        if (here && follow) toEnd();
        return;
      }
      case "chatFailed":
        if (asked) asked = ""; // the text is still in the field
        if (o.problem === "gone" && chat && chat.id === o.id) {
          chat = null;
          wanted = "";
        }
        if (isOpen()) problem(o.problem);
        break;
    }
    if (isOpen()) drawAll();
  }

  window.ChatUI = { open, close, isOpen, message };
})();
