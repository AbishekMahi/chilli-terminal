/* Local models, the small part that is always loaded: entry in the + menu and the palette, the label on a session, and the
   messages of the window (app/LocalHost.cs). The dialog and the card (local.js, local-model.js, local.css) load on first use.
   Load after start.js, launchers.js and ui-agent.js: it wraps their route, plusMenu, items, drawCards and drawStatus. */
(function () {
  "use strict";
  // a processor: the model runs on this computer
  P.local =
    '<rect x="6" y="6" width="12" height="12" rx="2"/><path d="M10 10h4v4h-4zM9 3v3M15 3v3M9 18v3M15 18v3M3 9h3M3 15h3M18 9h3M18 15h3"/>';

  let ready = null;
  function withLocal() {
    if (window.LocalUI) return Promise.resolve(window.LocalUI);
    if (!ready) {
      const css = document.createElement("link");
      css.rel = "stylesheet";
      css.href = "local.css";
      document.head.append(css);
      ready = loadScript("local-model.js")
        .then(() => loadScript("local.js"))
        .then(() => window.LocalUI)
        .catch(e => {
          ready = null;
          css.remove();
          toast("The page for local models could not load. Close Chilli's window and open it again.", "err");
          throw e;
        });
    }
    return ready;
  }
  const use = action =>
    withLocal()
      .then(action)
      .catch(() => {}); // already said in withLocal
  const open = wanted => use(ui => ui.open(wanted));

  // the Models page and the switch menu of the built-in engine: models-core.js, models.js, models.css
  let modelsReady = null;
  function withModels() {
    if (window.ModelsUI) return Promise.resolve(window.ModelsUI);
    if (!modelsReady) {
      const css = document.createElement("link");
      css.rel = "stylesheet";
      css.href = "models.css";
      document.head.append(css);
      modelsReady = loadScript("models-core.js")
        .then(() => loadScript("models.js"))
        .then(() => window.ModelsUI)
        .catch(e => {
          modelsReady = null;
          css.remove();
          toast("The Models page could not load. Close Chilli's window and open it again.", "err");
          throw e;
        });
    }
    return modelsReady;
  }
  const useModels = action =>
    withModels()
      .then(action)
      .catch(() => {}); // already said in withModels
  const models = () => useModels(ui => ui.open());

  // the chat with the built-in model: chat-core.js, chat-services.js, chat.js, chat.css. It uses the texts and the menu of the Models page
  let chatReady = null;
  function withChat() {
    if (window.ChatUI) return Promise.resolve(window.ChatUI);
    if (!chatReady) {
      const css = document.createElement("link");
      css.rel = "stylesheet";
      css.href = "chat.css";
      document.head.append(css);
      chatReady = withModels()
        .then(() => loadScript("chat-core.js"))
        .then(() => loadScript("chat-services.js"))
        .then(() => loadScript("chat.js"))
        .then(() => window.ChatUI)
        .catch(e => {
          chatReady = null;
          css.remove();
          toast("The chat could not load. Close Chilli's window and open it again.", "err");
          throw e;
        });
    }
    return chatReady;
  }
  const chat = opts =>
    withChat()
      .then(ui => ui.open(opts))
      .catch(() => {}); // already said in withChat
  window.localModels = { open, models, chat };

  /* ---------- the label of a local session ---------- */
  const modelOf = t => (t.local && t.local.model) || "";
  const builtIn = t => t.local.server === "chilli";
  const chipText = t => "local: " + (modelOf(t) || "not known");
  const tip = t =>
    "Started with a local model" +
    (modelOf(t) ? ": " + modelOf(t) + (builtIn(t) ? "" : " at 127.0.0.1:" + t.local.port) : "") +
    ". The agent may still open web pages.";
  const drawCards0 = window.drawCards;
  window.drawCards = function () {
    const result = drawCards0.apply(this, arguments);
    if (!tabs.some(t => t.local)) return result;
    const strip = document.body.classList.contains("tabs-top");
    for (const card of $$("#cards .card[data-id]")) {
      const t = byId[+card.dataset.id];
      if (!t || !t.local || card.querySelector(".localb")) continue;
      const badge = document.createElement("span");
      badge.className = "localb";
      badge.textContent = "local";
      badge.title = tip(t);
      const folderLine = !strip && card.querySelector(".b"),
        titleLine = card.querySelector(".a") || card;
      if (folderLine) folderLine.prepend(badge);
      else titleLine.insertBefore(badge, titleLine.querySelector(".st"));
    }
    return result;
  };
  const drawStatus0 = window.drawStatus;
  window.drawStatus = function () {
    const result = drawStatus0.apply(this, arguments);
    const t = active;
    if (t && t.local) {
      const chip = document.createElement("button");
      chip.type = "button";
      chip.id = "cLocal";
      chip.className = "chip localchip" + (t.local.silent ? " silent" : "");
      chip.textContent = chipText(t) + (t.local.silent ? ", not answering" : "");
      chip.title = tip(t) + (builtIn(t) ? " Click to switch the model." : " Click for details.");
      if (builtIn(t)) chip.setAttribute("aria-haspopup", "menu");
      chip.onclick = () => (builtIn(t) ? useModels(ui => ui.menu(chip)) : use(ui => ui.details(t)));
      $("#chips").prepend(chip);
    }
    return result;
  };
  // Without exact numbers of the agent the page assumes the context of a cloud model
  const ctxInfo0 = window.ctxInfo;
  window.ctxInfo = function (usage) {
    const t = usage.exact ? null : tabs.find(x => x.usage === usage),
      size = (t && t.local && t.local.context) || 0;
    if (!size) return ctxInfo0.apply(this, arguments);
    const used = usage.input + usage.cacheRead + usage.cacheWrite + usage.output;
    return { pct: Math.min(100, Math.round((used / size) * 100)), size, used, est: true };
  };
  function redraw() {
    drawCards();
    drawStatus();
    drawCtx();
  }

  /* ---------- messages of the window ---------- */
  const route0 = window.route;
  window.route = function (o) {
    switch (o && o.t) {
      case "localInfo": {
        const t = byId[o.id];
        if (!t) return;
        t.local = {
          agent: String(o.agent),
          server: String(o.server),
          port: +o.port,
          model: cleanText(String(o.model), 128),
          context: +o.context || 0,
        };
        if (t.newMsg) t.newMsg.local = true; // the ticket of the first start is used up; the window has the details now
        redraw();
        return;
      }
      case "localDown": {
        const t = byId[o.id];
        if (t) use(ui => ui.down(t, String(o.problem)));
        return;
      }
      case "localFound":
      case "localReady":
        if (window.LocalUI) LocalUI.message(o);
        return;
      case "modelsList":
      case "modelsFound":
      case "modelsFiles":
      case "modelsSize":
      case "modelsSwitched":
      case "modelsAdded":
        if (window.ModelsUI) ModelsUI.message(o);
        return;
      case "chatState":
      case "chatOne":
      case "chatPart":
      case "chatEnd":
      case "chatFailed":
      case "chatFiles":
      case "chatFound":
      case "chatAdded":
      case "chatService":
        if (window.ChatUI) ChatUI.message(o);
        return;
      case "startFolder":
        if (window.LocalUI && LocalUI.folder(o)) return;
        break;
    }
    const result = route0.apply(this, arguments);
    if (o && o.t === "sessions") J({ t: "local", op: "list", open: tabs.map(t => t.id) });
    return result;
  };

  /* ---------- where it is found ---------- */
  const plusMenu0 = window.plusMenu;
  window.plusMenu = function () {
    const result = plusMenu0.apply(this, arguments);
    const menu = $("#menu"),
      entry = document.createElement("div"),
      after = [...menu.children].find(x => x.textContent === "New shell");
    entry.textContent = "Local model…";
    entry.dataset.icon = "local";
    entry.onclick = () => {
      menu.classList.remove("on");
      open();
    };
    const talk = document.createElement("div");
    talk.textContent = "Chat with a local model";
    talk.dataset.icon = "chat";
    talk.onclick = () => {
      menu.classList.remove("on");
      chat({ fresh: true });
    };
    if (after) after.before(entry, talk);
    else menu.append(entry, talk);
    return result;
  };
  const items0 = window.items;
  window.items = function () {
    const list = items0();
    list.push({
      label: "New session with a local model",
      hint: "Built in, Ollama, LM Studio, llama.cpp",
      fn: () => open(),
    });
    list.push({
      label: "Chat with a local model",
      hint: "Private, on this computer, no agent",
      fn: () => chat({ fresh: true }),
    });
    list.push({ label: "Models: download, add or remove", hint: "Built-in local models", fn: models });
    return list;
  };
})();
