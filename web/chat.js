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
    TALLEST = 220,
    MOST_DRAFTS = 50;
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
    settingsTimer = 0,
    unsaved = null, // { id, settings } of a chat, changed but not sent to the window yet
    fresh = null, // settings of a chat that has no message yet, null = the ones for new chats
    given = [], // text files for the next message, { name, text }
    atHome = false, // a built-in model was chosen before the window told its settings
    added = "", // id of a service just added: this chat uses it as soon as the window lists it
    form = null, // the open form: { kind: "service" | "web", service }
    found = null, // ids of the chats with the words of the search, null = no search
    searchTimer = 0;
  const drafts = new Map(); // by the id of the chat: what was written there and not sent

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
  // small models often write "**text **", which is no bold text by the rules and would show its stars
  let reader = null;
  const looseBold = {
    name: "looseBold",
    level: "inline",
    start: s => s.indexOf("**"),
    tokenizer(s) {
      if (!s.startsWith("**")) return;
      const end = s.indexOf("**", 2),
        text = s.slice(2, end);
      if (end < 0 || !/^[^\s*]/.test(text) || !/[ \t]$/.test(text) || /[\n`]/.test(text) || s[end + 2] === "*") return;
      return { type: "looseBold", raw: s.slice(0, end + 2), tokens: this.lexer.inlineTokens(text.trimEnd()) };
    },
    renderer(t) {
      return "<strong>" + this.parser.parseInline(t.tokens) + "</strong>";
    },
  };
  // they also write an arrow or a sign as a formula: $\rightarrow$, $\text{⚙}$, $\⚙$. Only these; prices and code stay as they are
  const SIGNS = {
    rightarrow: "→",
    to: "→",
    leftarrow: "←",
    uparrow: "↑",
    downarrow: "↓",
    times: "×",
    approx: "≈",
    leq: "≤",
    geq: "≥",
  };
  const sign = {
    name: "sign",
    level: "inline",
    start: s => s.indexOf("$\\"),
    tokenizer(s) {
      const m = /^\$\\(?:([a-z]+)|text\{([^{}$\n]{1,60})\}|([^\sa-z0-9{}$\\]{1,8}))\s*\$/i.exec(s),
        text = m && (m[1] ? Object.hasOwn(SIGNS, m[1]) && SIGNS[m[1]] : m[2] || m[3]);
      if (text) return { type: "sign", raw: m[0], text };
    },
    renderer: t => t.text.replace(/[&<>"]/g, c => "&#" + c.charCodeAt(0) + ";"),
  };
  function markdown(text) {
    if (!window.DOMPurify || !window.marked) return plain(text);
    // a reader of its own: the file viewer keeps to the rules
    reader ||= new marked.Marked({ extensions: [looseBold, sign] });
    const d = el("div", "md-body");
    try {
      d.innerHTML = DOMPurify.sanitize(reader.parse(text), {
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
    d.append(el("summary", "", "Thoughts"), markdown(text));
    return d;
  }
  function fileParts(m) {
    return (m.files || []).map(f => {
      const d = el("details", "chfile");
      d.append(el("summary", "", cleanText(f.name, 80)), el("div", "", f.text));
      return d;
    });
  }
  // the pages a search found: outside links, checked like those of the model
  function sourcesPart(list) {
    const box = el("div", "chsources"),
      ol = el("ol");
    for (const s of list) {
      const li = el("li"),
        a = el("a", "", cleanText(s.title, 150)),
        check = linkCheck(s.url, "");
      if (check.kind === "web") {
        a.href = s.url;
        a.target = "_blank";
        a.rel = "noreferrer";
        a.title = linkTip(s.url);
      }
      const host = cleanText(check.host || "", 80);
      li.append(a, el("small", "", s.via ? host + ", with the help of " + cleanText(s.via, 40) : host));
      ol.append(li);
    }
    box.append(el("small", "", "Sources"), ol);
    return box;
  }
  function messageNode(m, last, at) {
    const row = el("article", "chmsg " + (m.role === "user" ? "chuser" : "chmodel"));
    row.setAttribute("aria-label", m.role === "user" ? "You" : "Model");
    if (m.role === "user") {
      row.append(...fileParts(m));
      if (m.text) row.append(el("div", "chsaid", m.text));
      const acts = el("div", "chacts");
      if (m.text) acts.append(iconButton("copy", "Copy the question", () => copy(m.text)));
      acts.append(iconButton("edit", "Change the question and ask again", () => edit(row, m, at)));
      row.append(acts);
      return row;
    }
    if (m.thought) row.append(thoughtPart(m.thought));
    const d = markdown(m.text);
    if (m.text) row.append(d);
    finish(d);
    if (m.sources && m.sources.length) row.append(sourcesPart(m.sources));
    for (const x of m.missed || []) row.append(el("p", "chnote", cleanText(C.missedText(C.hostOf(x.url), x.why), 300)));
    const note = C.endText(m.end);
    if (note) row.append(el("p", "chnote", note));
    const acts = el("div", "chacts");
    if (m.text) acts.append(iconButton("copy", "Copy the answer", () => copy(m.text)));
    if (last) {
      acts.append(iconButton("refresh", "Answer again", e => again(e)));
      const facts = C.facts(m, held());
      if (facts) acts.append(el("small", "", facts));
      else if (m.model) acts.append(el("small", "", cleanText(m.model, 250)));
    } else if (m.model) acts.append(el("small", "", cleanText(m.model, 80)));
    row.append(acts);
    return row;
  }
  // the context of the model that answers, 0 = not known
  const held = () => (!serviceNow() && st && st.model ? st.model.context : 0);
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
        context = last ? held() : 0;
      want.push([
        [chat.id, i, m.role, m.end, last, context, m.used, (m.files || []).length, m.text.length, m.text].join("|"),
        () => messageNode(m, last, i),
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
    live = {
      id,
      text: from.text || "",
      thought: from.thought || "",
      read: from.read == null ? -1 : +from.read,
      node,
      timer: 0,
    };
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
    if (live.thought) {
      // the thoughts are complete long before the answer is
      if (live.drawn !== live.thought) live.part = thoughtPart(live.thought, open);
      live.drawn = live.thought;
      live.node.append(live.part);
    }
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
  // The settings that count for the chat on the screen. The context size is the one of the engine, for all chats
  function settingsNow() {
    const defaults = (st && st.settings) || {};
    // a chat without settings of its own is from before there were services
    const own = chat ? chat.settings || { ...defaults, service: "", model: "", web: false } : fresh;
    return { ...(own || defaults), context: defaults.context || 0 };
  }
  // the user's own service that answers here. null = the model on this computer, or the service is gone
  function serviceNow() {
    const id = st && settingsNow().service;
    return (id && (st.services || []).find(s => s.id === id)) || null;
  }
  // The line below the field must be able to say where the text goes, else nothing is sent. "" = fine
  const unknown = () => (!st ? "loading" : settingsNow().service && !serviceNow() ? "svcgone" : "");
  // what goes with a question: a search that was removed since is not asked for
  const toSend = () => ({ ...settingsNow(), web: !!searching() });
  const searching = () => (st && st.web && settingsNow().web ? st.web.provider : "");
  function edit(row, m, at) {
    if (busy()) return problem("busy");
    const text = el("textarea", "chedit"),
      acts = el("div", "chacts"),
      later = chat.messages.slice(at + 1).some(x => x.role === "user"),
      stop = () => {
        const again = messageNode(m, false, at);
        again.chKey = row.chKey;
        row.replaceWith(again);
        again.querySelector(".chacts button").focus();
      },
      go = e => {
        const t = text.value.trim();
        if (!trusted(e) || !t || !chat) return;
        if (busy()) return problem("busy");
        if (unknown()) return problem(unknown());
        if (t.length > C.MAX_MESSAGE) return problem("message");
        problem("");
        saveSettings();
        keepDraft();
        asked = "edit";
        send("edit", { id: chat.id, at, text: t, pages: linksOf(t).map(l => l.url), settings: toSend() });
        drawBar();
      };
    text.value = m.text;
    text.setAttribute("aria-label", "Your question");
    text.onkeydown = e => {
      if (e.isComposing) return;
      if (e.key === "Escape") {
        e.stopPropagation();
        stop();
      } else if (e.key === "Enter" && !e.shiftKey) {
        e.preventDefault();
        go(e);
      }
    };
    acts.append(button("Ask again", go, "pill go"), button("Cancel", stop));
    row.textContent = "";
    const links = el("div", "chfiles"),
      opens = el("p", "chnote"),
      drawOpens = () => {
        linkChips(links, text.value, drawOpens);
        opens.textContent = C.goesTo(serviceNow(), searching(), linksOf(text.value));
        opens.hidden = links.hidden;
      };
    text.oninput = drawOpens;
    drawOpens();
    row.append(...fileParts(m), text, links, opens);
    if (later) row.append(el("p", "chnote", "This goes on in a copy. The messages after it stay in this chat."));
    row.append(acts);
    text.style.height = Math.min(TALLEST, text.scrollHeight + 2) + "px";
    text.focus();
  }

  /* ---------- what is written and not sent, and files ---------- */
  function keepDraft() {
    const id = chat ? chat.id : "",
      text = parts.input.value;
    drafts.delete(id);
    if (text || given.length) drafts.set(id, { text, given });
    if (drafts.size > MOST_DRAFTS) drafts.delete(drafts.keys().next().value);
  }
  function takeDraft() {
    const d = drafts.get(chat ? chat.id : "") || { text: "", given: [] };
    parts.input.value = d.text;
    given = d.given;
    drawFiles();
    grow();
  }
  function drawFiles() {
    parts.files.textContent = "";
    parts.files.hidden = !given.length;
    given.forEach((f, i) => {
      const chip = el("span", "chchip"),
        name = cleanText(f.name, 80);
      chip.append(
        el("span", "", name),
        iconButton("close", "Remove " + name, () => {
          given = given.filter((x, n) => n !== i);
          drawFiles();
          parts.input.focus();
        }),
      );
      parts.files.append(chip);
    });
  }
  /* links in the question: Chilli opens them, unless the user takes one out for this message */
  let leftOut = new Set();
  const linksOf = text => C.linksIn(text).filter(l => !leftOut.has(l.url));
  function linkChips(box, text, changed) {
    const list = linksOf(text);
    box.textContent = "";
    box.hidden = !list.length;
    for (const l of list) {
      const chip = el("span", "chchip chlink"),
        host = cleanText(l.host, 80);
      chip.append(
        el("span", "", "Opens " + host),
        iconButton("close", "Do not open " + host, () => {
          leftOut.add(l.url);
          changed();
        }),
      );
      chip.title = cleanText(l.url, 300);
      box.append(chip);
    }
  }
  function drawLinks() {
    const text = parts.input.value,
      key = linksOf(text)
        .map(l => l.url)
        .join("\n");
    if (!text.includes("://")) leftOut.clear();
    if (key === parts.links.key) return;
    parts.links.key = key;
    linkChips(parts.links, text, () => {
      drawLinks();
      parts.input.focus();
    });
    if (st) drawBar();
  }
  function showAttach(on) {
    const had = parts.attach.contains(document.activeElement);
    parts.attach.hidden = !on;
    parts.clip.setAttribute("aria-expanded", String(on));
    if (on) parts.attach.firstChild.focus();
    else if (had) parts.clip.focus();
  }
  function addFiles(files, code) {
    const all = [...given, ...files];
    if (all.length > C.MAX_FILES || all.reduce((n, f) => n + f.text.length, 0) > C.MAX_FILE_TEXT) code = "files";
    else given = all;
    problem(code || "");
    drawFiles();
    parts.input.focus();
  }
  // dropped on the page: the browser hands over the text, never the place of the file
  async function dropped(files) {
    const out = [];
    let code = files.length > C.MAX_FILES ? "files" : "";
    for (const f of [...files].slice(0, C.MAX_FILES))
      try {
        if (f.size > C.MAX_FILE_TEXT * 4) code = "files";
        else {
          const text = new TextDecoder("utf-8", { fatal: true }).decode(await f.arrayBuffer());
          if (text.includes("\0")) code = "nottext";
          else out.push({ name: f.name, text: text.replace(/\r\n/g, "\n") });
        }
      } catch (e) {
        code = e instanceof TypeError ? "nottext" : "unread";
      }
    addFiles(out, code);
  }

  function ask(e) {
    const text = parts.input.value.trim();
    if (!trusted(e) || (!text && !given.length)) return;
    if (busy()) return problem("busy");
    if (unknown()) return problem(unknown());
    if (!settingsNow().service && !st.model) return problem("model");
    if (text.length > C.MAX_MESSAGE) return problem("message");
    problem("");
    asked = "send";
    saveSettings();
    send("send", {
      id: chat ? chat.id : "",
      text,
      files: given,
      pages: linksOf(text).map(l => l.url),
      settings: toSend(),
    });
    drawBar();
  }
  function again(e) {
    if (!trusted(e) || !chat) return;
    if (busy()) return problem("busy");
    if (unknown()) return problem(unknown());
    problem("");
    saveSettings();
    send("again", { id: chat.id, settings: toSend() });
  }
  function problem(code, detail) {
    const p = parts.problem;
    p.textContent = "";
    p.hidden = !code;
    if (!code) return;
    p.append(el("span", "", C.problemText(code, M.problemText) + C.saidText(detail && cleanText(detail, 300))));
    const own = serviceNow();
    if (/^svc(key|model|connect|moved|answer|limit)$/.test(code) && own)
      p.append(button("Open the service", () => showForm("service", own)));
    if (/^web/.test(code)) p.append(button("Web search", () => showForm("web")));
    if (code === "model" || code === "svcgone") p.append(button("Choose a model", () => pickModel()));
    if (code === "long") p.append(button("Settings", () => showSettings(true)));
  }
  function grow() {
    const i = parts.input;
    drawLinks();
    i.style.height = "auto";
    i.style.height = Math.min(TALLEST, i.scrollHeight + 2) + "px";
  }

  /* ---------- the bar on top and the button to send ---------- */
  function drawBar() {
    const m = st && st.model,
      s = st && settingsNow(),
      own = serviceNow();
    parts.title.textContent = chat ? cleanText(chat.title, 80) : "New chat";
    const name = own ? cleanText(s.model, 200) : s && s.service ? "" : m ? cleanText(m.label, 200) : "";
    parts.model.firstChild.textContent = name || (st ? "Choose a model" : "Loading…");
    parts.model.title = name
      ? name + (own ? " from " + cleanText(own.name, 40) : "") + ". Click to switch the model."
      : "Choose the model that answers";
    // said before the message is sent: where it goes
    const away = C.goesTo(own, searching(), linksOf(parts.input.value));
    parts.away.textContent = away;
    parts.away.hidden = !away;
    parts.web.setAttribute("aria-pressed", !!searching());
    parts.web.title = searching() ? "Web search is on for this chat" : "Search the web with each question";
    parts.empty.querySelector("h2").textContent = own ? "Ask " + name : "Ask the model on this computer";
    parts.empty.querySelector("p").textContent =
      (away ? away : "Nothing leaves your computer.") +
      " The model sees only what you write or attach, and runs no commands.";
    const writing = busy();
    parts.go.hidden = writing;
    parts.stop.hidden = !writing;
    parts.none.hidden = !st || !!m || !!own;
  }
  // The choice counts for this chat and for new ones
  function answerWith(service, model) {
    if (!st) return;
    defaults({ ...st.settings, service, model });
    own({ ...settingsNow(), service, model });
    problem("");
    drawAll();
    drawSettings(true);
  }
  function pickModel() {
    const s = st && settingsNow(),
      items = [];
    for (const x of (st && st.services) || [])
      for (const model of x.models)
        items.push({
          name: model,
          note: cleanText(x.name, 40) + (x.here ? ", on this computer" : ", over the network"),
          on: s.service === x.id && s.model === model,
          pick: () => answerWith(x.id, model),
        });
    ModelsUI.menu(parts.model, {
      items,
      add: () => showForm("service", null),
      local: () => st && settingsNow().service && answerWith("", ""),
    });
  }
  function toggleWeb(e) {
    if (!trusted(e) || !st) return;
    if (!st.web || !st.web.provider) return showForm("web", null, true);
    change("web", !settingsNow().web);
    drawBar();
  }

  /* ---------- the list of chats ---------- */
  function drawList() {
    const list = parts.chats,
      all = (st && st.chats) || [],
      words = parts.search.value.trim().toLowerCase(),
      rows = words ? all.filter(c => c.title.toLowerCase().includes(words) || (found && found.includes(c.id))) : all,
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
    if (st && !rows.length)
      list.append(
        el("p", "chnote", words ? "No chat with these words." : "Your chats appear here. They stay on this computer."),
      );
    const to = focused && list.querySelector('[data-id="' + focused + '"]');
    if (to) to.focus();
  }
  // the words are looked up in the messages too, by the window
  function search() {
    found = null;
    clearTimeout(searchTimer);
    const text = parts.search.value.trim();
    searchTimer = setTimeout(() => send("search", { text }), 250);
    drawList();
  }
  function openChat(id) {
    if (chat && chat.id === id && wanted === id) return parts.input.focus();
    saveSettings();
    wanted = id;
    if (narrow()) box.classList.remove("chlisted");
    problem("");
    send("open", { id });
  }
  function newChat() {
    if (chat) {
      saveSettings();
      keepDraft();
    }
    wanted = "";
    chat = null;
    fresh = null;
    takeDraft();
    if (live) endLive(); // it goes on in its chat; opened again, the window sends what it has
    if (narrow()) box.classList.remove("chlisted");
    problem("");
    drawAll();
    ChatTabs.shown("", "");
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
        if (unsaved && unsaved.id === c.id) unsaved = null;
        send("delete", { id: c.id });
        drafts.delete(c.id);
        if (chat && chat.id === c.id) {
          chat = null; // nothing of it is kept
          parts.input.value = "";
          given = [];
          newChat();
        }
      },
    );
  }

  /* ---------- settings ---------- */
  function change(key, value) {
    if (!st) return;
    if (key === "context") defaults({ ...st.settings, context: value });
    else own({ ...settingsNow(), [key]: value });
  }
  let defaultsChanged = false;
  function defaults(settings) {
    st.settings = settings;
    defaultsChanged = true;
    saveSoon();
  }
  function own(settings) {
    if (chat) {
      chat.settings = settings;
      unsaved = { id: chat.id, settings };
      saveSoon();
    } else fresh = settings; // saved with the first message
    drawPresets();
  }
  function saveSoon() {
    clearTimeout(settingsTimer);
    settingsTimer = setTimeout(saveSettings, 400); // typing is one change
  }
  function saveSettings() {
    if (!settingsTimer) return;
    clearTimeout(settingsTimer);
    settingsTimer = 0;
    if (defaultsChanged) send("settings", { settings: st.settings });
    if (unsaved) send("settings", unsaved);
    defaultsChanged = false;
    unsaved = null;
  }

  /* ---------- presets ---------- */
  function drawPresets() {
    const box = parts.presets;
    if (!settingsOpen || !st || !box) return;
    const list = st.presets || [],
      now = settingsNow(),
      at = list.findIndex(p => C.sameSettings(p.settings, now)),
      keep = box.contains(document.activeElement) ? document.activeElement.dataset.key : "";
    box.textContent = "";
    const s = el("select");
    s.id = "ch-preset";
    s.dataset.key = "select";
    for (const [i, name] of [
      [-1, list.length ? "None of these" : "No presets yet"],
      ...list.map((p, n) => [n, p.name]),
    ]) {
      const o = el("option", "", cleanText(name, 40));
      o.value = i;
      s.append(o);
    }
    s.value = String(at);
    s.onchange = e => {
      const p = list[+s.value];
      if (!trusted(e) || !p) return;
      own({ ...p.settings, context: now.context, service: now.service, model: now.model, web: now.web });
      drawSettings(true);
    };
    const save = button("Save as preset…", () => namePreset());
    save.dataset.key = "save";
    const row = el("div", "chbuttons");
    row.append(save);
    if (at >= 0)
      row.append(button("Delete preset", e => trusted(e) && presets(list.filter((p, i) => i !== at)), "pill"));
    if (!C.sameSettings(st.settings, now))
      row.append(
        button("Use for new chats", e => {
          if (!trusted(e)) return;
          defaults({ ...now, web: false });
          drawPresets();
          toast("New chats start with these settings", "ok");
        }),
      );
    box.append(field("Preset", s), row);
    const back = keep && box.querySelector('[data-key="' + keep + '"]');
    if (back) back.focus();
  }
  function presets(list) {
    st.presets = list;
    send("presets", { presets: list });
    drawPresets();
  }
  function namePreset() {
    const input = el("input", "chname");
    input.type = "text";
    input.maxLength = 40;
    input.placeholder = "For example: Short answers";
    input.setAttribute("aria-label", "Name of the preset");
    showDialog(
      "Save these settings as a preset",
      [input],
      [
        ["Cancel", ""],
        ["Save preset", "go"],
      ],
      1,
      i => {
        const name = input.value.trim();
        if (i !== 1 || !name) return;
        const rest = (st.presets || []).filter(p => p.name !== name);
        if (rest.length >= C.MAX_PRESETS) return toast("You have " + C.MAX_PRESETS + " presets. Delete one first.");
        presets([...rest, { name, settings: C.atHome(settingsNow()) }]);
      },
    );
    input.focus();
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
  // the user's own services and the search, for all chats
  function servicesPart() {
    const box = el("section", "chown"),
      rows = el("div", "chbuttons"),
      w = C.SEARCHES.find(x => x.id === (st.web && st.web.provider));
    for (const s of st.services || []) rows.append(button(cleanText(s.name, 40) + "…", () => showForm("service", s)));
    rows.append(button("Add your own service…", () => showForm("service", null)));
    box.append(
      el("h3", "", "Your own services"),
      el(
        "p",
        "chnote",
        "Chat with a model on the internet or on another computer, with your key. The whole chat and its files go there.",
      ),
      rows,
      el("h3", "", "Web search"),
      el(
        "p",
        "chnote",
        (w ? "Set up with " + w.name + ". " : "") +
          "With the globe on, your question goes to the search service and the results to the model.",
      ),
      button(w ? "Change web search…" : "Set up web search…", () => showForm("web")),
    );
    if (st.lost)
      box.prepend(el("p", "chnote", "Your saved services could not be opened on this computer. Add them again."));
    return box;
  }
  // turnOn: this chat searches as soon as the form is saved
  function showForm(kind, service, turnOn) {
    if (!st) return;
    form = { kind, service: service || null, turnOn };
    settingsOpen = true;
    parts.gear.setAttribute("aria-expanded", true);
    drawSettings(true);
    const first = parts.settings.querySelector("input, select");
    if (first) first.focus();
  }
  function drawForm(p) {
    const turnOn = form.turnOn,
      isNew = !form.service;
    const head = el("header"),
      kind = form.kind,
      back = done => {
        form = null;
        drawSettings(true);
        if (done) toast(done.op === "serviceDelete" ? "Deleted" : "Saved", "ok");
        if (done && done.op === "serviceSave" && isNew) added = done.id;
        if (done && done.op === "webSave" && turnOn) change("web", true);
        if (settingsOpen) parts.gear.focus();
      };
    head.append(
      el("h2", "", kind === "web" ? "Web search" : form.service ? "Change service" : "Add your own service"),
      iconButton("close", "Back to the settings", () => back()),
    );
    p.textContent = "";
    p.append(head, kind === "web" ? ChatForms.web(st.web || {}, { back }) : ChatForms.service(form.service, { back }));
    form.drawn = true;
  }
  // only the engine on this computer has these
  const localFields = (s, m) => [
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
        ? "For all chats. Sessions use this model now, so a change waits until they are closed."
        : "For all chats: how much text the model holds at a time. Smaller needs less memory. A change loads the model again.",
    ),
  ];
  function drawSettings(anyway) {
    const p = parts.settings;
    p.hidden = !settingsOpen;
    if (!settingsOpen || !st) return;
    if (form) {
      if (anyway || !form.drawn) drawForm(p);
      return;
    }
    if (!anyway && p.contains(document.activeElement) && p.children.length) return; // never under the user's hands
    const s = settingsNow(),
      m = st.model,
      away = !!s.service,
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
    const stops = el("textarea");
    stops.id = "ch-stops";
    stops.rows = 2;
    stops.value = (s.stops || []).join("\n");
    stops.oninput = e => trusted(e) && change("stops", C.stops(stops.value));
    const json = el("input");
    json.id = "ch-json";
    json.type = "checkbox";
    json.checked = !!s.json;
    json.onchange = e => trusted(e) && change("json", json.checked);
    parts.presets = el("div");
    const extra = el("details");
    extra.open = !!more;
    extra.append(
      el("summary", "", "More"),
      ...C.NUMBERS.filter(f => !away || !["topK", "minP", "repeat"].includes(f.key)).map(f =>
        field(f.name, numberInput(f, s[f.key]), f.tip),
      ),
      field("Stop at", stops, "The answer ends before one of these words. One on each line."),
      field(
        "Answer in JSON",
        json,
        "For data you want to use in a program. Say in your message which fields you need.",
      ),
    );
    p.append(
      head,
      parts.presets,
      el("p", "chnote", "For this chat, from the next message on."),
      ...(away
        ? [
            el(
              "p",
              "chnote",
              "How long the model thinks and how much it holds is up to the service. A setting it does not know is left out.",
            ),
          ]
        : localFields(s, m)),
      field("Longest answer", select("longest", withValue(C.LONGEST, s.longest || 0), s.longest || 0)),
      field(
        "Creativity",
        numberInput({ key: "temperature", least: 0, most: 2, step: 0.1 }, s.temperature),
        "0 is exact, 0.7 is balanced, above 1 is playful.",
      ),
      field("Instructions", own, "The model reads this before every chat."),
      extra,
      servicesPart(),
    );
    if (chat) {
      const line = el("div", "chid");
      line.append(
        el("small", "", "Id of this chat"),
        el("code", "", chat.id),
        iconButton("copy", "Copy the id", () => copy(chat.id)),
      );
      const id = chat.id,
        out = el("div", "chbuttons");
      out.append(
        button(
          "Save as text…",
          () => send("export", { id, markdown: true }),
          "pill",
          "A Markdown file to read or print",
        ),
        button("Save as file…", () => send("export", { id }), "pill", "A file that Chilli can import again"),
      );
      p.append(out, line);
    }
    drawPresets();
  }
  const withValue = (list, v) => (list.some(x => x.value === v) ? list : [...list, { value: v, text: v + " tokens" }]);
  function showSettings(on) {
    settingsOpen = on;
    if (!on) saveSettings();
    form = null;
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
    box.setAttribute("aria-label", "Chat");
    const attach = iconButton("clip", "Attach", () => showAttach(parts.attach.hidden), "chattach"),
      bring = iconButton("folder", "Import a chat", () => send("import")),
      first = el("div", "chfirst"),
      side = el("aside"),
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
      search: el("input", "chsearch"),
      files: el("div", "chfiles"),
      links: el("div", "chfiles"),
      attach: el("div", "chfiles"),
      clip: null,
      go: iconButton("send", "Send (Enter)", ask, "chgo"),
      web: iconButton("globe", "Search the web", toggleWeb, "chweb"),
      away: el("p", "chaway"),
      stop: iconButton("stop", "Stop the answer", e => trusted(e) && send("stop"), "chstop"),
      settings: el("aside", "chsettings"),
    };
    side.className = "chside";
    parts.search.type = "search";
    parts.search.placeholder = "Search chats";
    parts.search.setAttribute("aria-label", "Search your chats");
    parts.search.oninput = search;
    parts.files.hidden = parts.links.hidden = parts.attach.hidden = true;
    first.append(button("New chat", newChat, "pill chnew"), bring);
    side.append(first, parts.search, parts.chats);
    parts.model.id = "chModel";
    parts.model.setAttribute("aria-haspopup", "menu");
    parts.model.append(el("span"), el("i", "", "▾"));
    parts.settings.setAttribute("aria-label", "Chat settings");
    top.append(
      iconButton("side", "Your chats", () => box.classList.toggle("chlisted"), "chtoggle"),
      parts.title,
      parts.model,
      parts.gear,
      iconButton("close", "Back to your sessions (Esc)", () => close()),
    );
    parts.empty.append(
      el("h2", "", "Ask the model on this computer"),
      el("p", "", "The model sees only what you write or attach, and runs no commands."),
    );
    parts.none.append(
      el("p", "", "You have no model chosen yet."),
      button("Choose a model", pickModel, "pill go"),
      button("Get a model…", () => localModels.models()),
      button("Use your own service…", () => showForm("service", null)),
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
    parts.away.setAttribute("role", "status");
    line.append(attach, parts.web, parts.input, parts.go, parts.stop);
    const choice = (text, title, act) => {
      const b = el("button", "chchoice", text);
      b.type = "button";
      b.title = title;
      b.onclick = e => {
        if (!trusted(e)) return;
        showAttach(false);
        act();
      };
      return b;
    };
    parts.clip = attach;
    parts.attach.append(
      choice("Text files…", "Choose files on this computer", () => send("attach")),
      choice(
        "Use the open page",
        "The text of the page you have open in the browser of Chilli, also where you signed in",
        () => send("page", { session: active ? active.id : 0 }),
      ),
    );
    parts.attach.onkeydown = e => {
      if (e.key !== "Escape") return;
      e.stopPropagation();
      showAttach(false);
    };
    showAttach(false);
    foot.append(parts.problem, parts.files, parts.attach, line, parts.links, parts.away);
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
        if (files && type === "dragover") e.dataTransfer.dropEffect = "copy";
        if (files && type === "drop") dropped(e.dataTransfer.files);
      });
    box.addEventListener("keydown", e => {
      const action = KEYMAP[combo(e)];
      if (action === "copy" || action === "paste") e.stopPropagation(); // the system does it in the field
    });
    const run0 = window.run;
    window.run = function (action) {
      if (isOpen()) {
        if (action === "closeTab") return $("#cfm") ? undefined : ChatTabs.close(chat ? chat.id : ""); // the page in front closes, not the session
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
    if (form) {
      form = null;
      return drawSettings(true);
    }
    if (settingsOpen) return showSettings(false);
    if (narrow() && box.classList.contains("chlisted")) return void box.classList.remove("chlisted");
    close();
  }
  // opts.model: the id of a built-in model the user has just chosen. opts.id: a saved chat. opts.fresh: a new one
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
    if (opts && opts.id && !(chat && chat.id === opts.id)) {
      saveSettings();
      wanted = opts.id;
      if (live) endLive();
      send("open", { id: wanted });
    } else if (opts && opts.fresh) newChat();
    else if (chat || wanted) send("open", { id: chat ? chat.id : wanted });
    if (opts && opts.model && !st) atHome = true;
    else if (opts && opts.model && settingsNow().service) answerWith("", "");
    if (opts && opts.model && !(st && st.model && st.model.id === opts.model))
      J({ t: "models", op: "use", id: opts.model });
    drawAll();
    ChatTabs.shown(chat && chat.id === wanted ? chat.id : "", chat ? cleanText(chat.title, 80) : "");
    parts.input.focus();
  }
  // its card was closed: the chat is saved, but opening the page starts a new one
  function forget(id) {
    if (!chat || chat.id !== id) return;
    saveSettings();
    keepDraft();
    chat = null;
    wanted = "";
    fresh = null;
    if (live) endLive();
    takeDraft();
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
    if (quiet) return; // the session that comes to the front draws the list
    drawCards();
    if (!tabs.length) return startPage.open();
    requestAnimationFrame(() => {
      fitAll();
      if (active) termFocus();
    });
  }

  /* ---------- messages of the window ---------- */
  function show(c) {
    if (!chat || chat.id !== c.id) {
      if (asked !== "send") keepDraft();
      chat = c;
      takeDraft();
    }
    chat = c;
    wanted = c.id;
    if (unsaved && unsaved.id === c.id) c.settings = unsaved.settings;
    if (isOpen()) ChatTabs.shown(c.id, cleanText(c.title, 80));
  }
  function message(o) {
    if (!box) return;
    switch (o.t) {
      case "chatState":
        // a change that is not saved yet is newer than what the window has
        st = defaultsChanged && st ? { ...o, settings: st.settings } : o;
        if (!o.problem) ChatTabs.known(o.chats);
        if (added) {
          const s = o.services.find(x => x.id === added);
          added = "";
          // a chat with messages stays where it is: its text goes to another place only when the user chooses that
          if (s && !(chat && chat.messages.length)) answerWith(s.id, s.models[0]);
          else if (s) toast(cleanText(s.name, 40) + " is added. Choose it in the model menu of this chat.");
        }
        if (atHome && !o.problem) {
          atHome = false;
          if (settingsNow().service) answerWith("", "");
        }
        ChatTabs.working(o.busy || "");
        if (o.problem) problem(o.problem);
        if (chat) chat.title = (o.chats.find(c => c.id === chat.id) || chat).title;
        break;
      case "chatOne": {
        // the answer to a question, or a chat that was asked for; anything else came too late
        if ((!asked || o.phone) && o.chat.id !== wanted) return;
        const other = !chat || chat.id !== o.chat.id;
        // a phone asked in this chat: what is typed here stays
        if (asked === "send" && !o.phone) {
          parts.input.value = "";
          given = [];
          drafts.delete(chat ? chat.id : "");
          drawFiles();
          grow();
        }
        endLive();
        show(o.chat);
        if (!o.phone) asked = "";
        if (o.live) ChatTabs.working(o.chat.id);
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
        ChatTabs.ended(o.id);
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
        if (isOpen()) problem(o.problem, o.detail);
        break;
      case "chatService":
        return ChatForms.message(o);
      case "chatFiles":
        return addFiles(o.files, o.problem);
      case "chatFound":
        found = o.ids;
        if (isOpen()) drawList();
        return;
      case "chatAdded":
        return openChat(o.id);
    }
    if (isOpen()) drawAll();
  }

  const current = () => ({ id: wanted });
  window.ChatUI = { open, close, isOpen, message, current, forget };
})();
