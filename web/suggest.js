/* A session suggests a launcher or a watcher (chilli-cli ui suggest-*; checks: app/UiSuggestCore.cs). Loaded by ui-agent.js on
   first use. Nothing here adds or starts anything without the user's own click; every text is shown with textContent. */
(function () {
  "use strict";
  const CLICK_GUARD_MS = 500;
  const KINDS = { claude: "Claude session", shell: "Shell", command: "Run a command" };
  const el = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x !== undefined) e.textContent = x;
    return e;
  };
  const fail = (error, message) => ({ ok: false, error, message });
  const shown = { ok: true, data: { shown: true } };
  const css = el("style");
  css.textContent = `#cfm .cfb.sg{width:min(560px,92vw);max-height:88vh;overflow:auto;outline:0}
.sg small{display:block;color:var(--muted);margin-bottom:3px}.sg .cfpre{max-height:none;margin-bottom:10px}`;
  document.head.appendChild(css);

  // why the window cannot take a suggestion now, or ""
  function blocked(a, ctx) {
    if (!ctx.enabled()) return fail("disabled", "disabled: the owner turned 'Let an agent control the window' off");
    if (a.deadline && Date.now() > a.deadline)
      return fail("window_busy", "the request arrived too late; nothing was shown");
    const pairing = [...document.querySelectorAll(".pairbox")].some(x => x.getClientRects().length);
    const why = ctx.busy() || (pairing || inDialog() || $("#wov") ? "a dialog is open" : "");
    if (why) return fail("window_busy", why);
    if (ctx.typing()) return fail("window_busy", "the user is typing: try again in a moment");
    return null;
  }

  function problem(l) {
    if (typeof window.addLauncher !== "function" || typeof window.launcherProblem !== "function")
      return "this window cannot add launchers";
    if (l.kind === "claude") {
      const p = parseLauncherOptions(l.cmd);
      if (p.error) return p.error;
      if (p.skip) return "a suggestion cannot skip permission questions";
      const bad = validateClaudePrompt(l.prompt);
      if (bad) return bad;
    }
    return String(window.launcherProblem(l) || "");
  }

  function launcherDialog(a) {
    const l = {
      id: Date.now(),
      name: a.name,
      folder: a.folder,
      kind: a.kind,
      cmd: a.cmd,
      prompt: a.prompt,
      group: a.group,
      account: a.account,
    };
    const why = problem(l);
    if (why) return fail("bad_request", why.slice(0, 200));
    const back = el("div", "cfm"),
      box = el("div", "cfb sg"),
      row = el("div", "cfr"),
      title = el("h4", "", "Add this launcher?");
    back.id = "cfm";
    title.id = "sgTitle";
    box.tabIndex = -1;
    box.setAttribute("role", "dialog");
    box.setAttribute("aria-modal", "true");
    box.setAttribute("aria-labelledby", "sgTitle");
    // the session chooses its own title: quoted and short, so it does not read as part of this sentence
    const who = byId[a.by] ? ', named "' + String(tabTitle(byId[a.by])).slice(0, 40) + '",' : "";
    box.append(
      title,
      el("p", "", "Session " + a.by + who + " suggests it. It is added to your launchers, not started."),
    );
    const field = (label, value) => {
      if (value) box.append(el("small", "", label), el("div", "cfpre", value));
    };
    field("Name", l.name);
    field("Type", KINDS[l.kind]);
    field("Folder", l.folder || "Home folder");
    if (a.folderMissing) box.append(el("p", "", "This folder does not exist."));
    field(l.kind === "command" ? "Command it runs" : "Claude options", l.cmd);
    if (l.kind === "command")
      box.append(el("p", "", "Running the launcher runs exactly this command. Chilli does not check what it may do."));
    field("First message", l.prompt);
    field("Account folder", l.account);
    if (a.accountMissing)
      box.append(
        el("p", "", "The account folder does not exist. Nothing is created: make it, then sign in there once."),
      );
    else if (l.account)
      box.append(el("p", "", "This folder exists already: its settings and hooks apply to sessions of this launcher."));
    field("Group", l.group);

    let from = performance.now();
    const drop = () => {
      document.removeEventListener("keydown", onKey, true);
      back.remove();
    };
    const close = () => {
      drop();
      termFocus();
    };
    const no = el("button", "pill", "Not now"),
      add = el("button", "pill go", "Add launcher");
    no.onclick = close;
    add.onclick = e => {
      // a click meant for something else must not land here
      if (!e.isTrusted || performance.now() - from < CLICK_GUARD_MS) return;
      close();
      const late = problem(l);
      if (late) return toast("Launcher not added: " + late);
      window.addLauncher(l);
      toast("Launcher added. It is in the + menu.");
    };
    // no button has the keyboard: Enter or Space typed for a session cannot accept
    const onKey = e => {
      if (!back.isConnected) return drop(); // another question took its place
      if (e.key === "Escape") {
        e.preventDefault();
        e.stopPropagation();
        close();
      } else if (e.key === "Tab") {
        e.preventDefault();
        if (performance.now() - from >= CLICK_GUARD_MS) (document.activeElement === no ? add : no).focus();
      } else if (!["Enter", " ", "Shift"].includes(e.key)) {
        // somebody is typing for a session: Tab, Tab, Enter of a shell must not reach the button
        from = performance.now();
        box.focus({ preventScroll: true });
      }
    };
    row.append(no, add);
    box.append(row);
    back.append(box);
    document.body.appendChild(back);
    document.addEventListener("keydown", onKey, true);
    setTimeout(() => box.focus({ preventScroll: true }), 0);
    return shown;
  }

  async function watcherForm(a, ctx) {
    if (!window.WatcherBrief) await loadScript("watcher-brief.js");
    // checked again: something may have opened while the file loaded
    const why = blocked(a, ctx);
    if (why) return why;
    await window.watcherSuggestForm({
      by: a.by,
      name: a.name,
      texts: a.texts || {},
      tasks: a.tasks || "",
      folders: a.folders || [],
      template: a.template || 0,
    });
    return shown;
  }

  window.Suggest = {
    async show(op, a, ctx) {
      const why = blocked(a, ctx);
      if (why) return why;
      if (op === "suggest-launcher") return launcherDialog(a);
      if (op === "suggest-watcher") return watcherForm(a, ctx);
      return fail("bad_request", "unknown op");
    },
  };
})();
