/* Launchers: the user's own one-click starters (folder, type, options, first message, group). They are in the + menu and are
   edited in Settings > Launchers. Kept in local storage. Also marks sessions that skip permissions or have extra folders. */
(function () {
  "use strict";
  const el = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt !== undefined) e.textContent = txt;
    return e;
  };
  const SEAL_ANSWER_MS = 8000;
  const KINDS = [
    ["claude", "Claude session"],
    ["shell", "Shell"],
    ["command", "Run a command"],
  ];
  // "projects" in config.json become launchers once, so there is one list to edit
  function migrate() {
    if (store.get("lmig", false) || typeof CFG === "undefined" || !Array.isArray(CFG.projects) || !CFG.projects.length)
      return;
    const v = store.get("launchers", []);
    const cur = Array.isArray(v) ? v : [];
    for (const p of CFG.projects)
      if (p && p.path && !cur.some(l => l.folder === p.path))
        cur.push({
          id: Date.now() + cur.length,
          name: p.name || p.path,
          folder: p.path,
          kind: "claude",
          cmd: "",
          prompt: "",
          group: "",
        });
    store.set("launchers", cur);
    store.set("lmig", true);
  }
  // "launchers" in config.json ([{"name","folder","kind":"claude"|"shell"}]) are added once each; a deleted one stays deleted.
  // Tools and agents can write this file, so options, commands and first messages in it are never read.
  function importCfg() {
    if (typeof CFG === "undefined" || !Array.isArray(CFG.launchers)) return;
    const seen = store.get("lcfg", []),
      done = Array.isArray(seen) ? seen : [],
      v = store.get("launchers", []),
      cur = Array.isArray(v) ? v : [];
    let n = 0;
    for (const c of CFG.launchers.slice(0, 50)) {
      if (!c || typeof c.name !== "string" || typeof c.folder !== "string") continue;
      const name = c.name.trim().slice(0, 80),
        folder = c.folder.trim(),
        kind = c.kind === "shell" ? "shell" : "claude",
        key = kind + "|" + name + "|" + folder;
      if (!name || !folder || done.includes(key)) continue;
      done.push(key);
      n++;
      if (!cur.some(l => l && l.name === name && l.folder === folder))
        cur.push({ id: Date.now() + cur.length, name, folder, kind, cmd: "", prompt: "", group: "" });
    }
    if (n) {
      store.set("launchers", cur);
      store.set("lcfg", done);
    }
  }
  const load = () => {
    migrate();
    importCfg();
    const v = store.get("launchers", []);
    return Array.isArray(v) ? v.filter(x => x && typeof x === "object") : [];
  };
  let list = load();
  const save = () => store.set("launchers", list);
  // UTF-16, as PowerShell's -EncodedCommand wants it
  const b64 = s => {
    let b = "";
    for (let i = 0; i < s.length; i++) {
      const c = s.charCodeAt(i);
      b += String.fromCharCode(c & 255, c >> 8);
    }
    return btoa(b);
  };
  // PowerShell quoting: every kind of single quote doubled with itself, so the window gets the exact text back
  const psq = s => "'" + String(s).replace(/['\u2018\u2019\u201A\u201B]/g, m => m + m) + "'";

  // Allow-list of Claude options: they end up on a command line, so anything else ("; calc", "$(...)") is refused
  const PERM = ["default", "acceptEdits", "plan"],
    safeWord = s => !!s && s.length <= 64 && s[0] !== "-" && /^[A-Za-z0-9._:-]+$/.test(s);
  function validateOptions(o) {
    o = String(o || "");
    if (o.length > 200) return "Claude options are longer than 200 characters.";
    if (/[\u0000-\u001f\u007f-\u009f]/.test(o)) return "Claude options have control characters or line breaks.";
    const tk = o.split(/\s+/).filter(Boolean);
    for (let i = 0; i < tk.length; i++) {
      const k = tk[i];
      if (k === "--resume" || k === "--continue") continue;
      if (k === "--model") {
        if (!safeWord(tk[++i])) return "--model needs a model name (letters, digits . - _ :).";
        continue;
      }
      if (k === "--permission-mode") {
        if (!PERM.includes(tk[++i])) return "--permission-mode must be default, acceptEdits or plan.";
        continue;
      }
      return (
        "Claude option " + k.slice(0, 40) + " is not allowed (only --model, --permission-mode, --resume, --continue)."
      );
    }
    return "";
  }
  window.validateClaudeOptions = validateOptions;
  // The first message is typed into Claude once it runs (app/FirstMessage.cs), so only control characters are refused
  function validatePrompt(p) {
    p = String(p || "");
    return /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f-\u009f]/.test(p)
      ? "A first message cannot contain control characters."
      : p.length > 16000
        ? "A first message is limited to 16000 characters."
        : "";
  }
  window.validateClaudePrompt = validatePrompt;
  // The two launcher-only options (web/launcher-opts.js) never go into "args", the strict list every other path uses. They
  // travel as "lopts" with the launcher's exact text and its seal, and the window checks them again (LauncherExtrasFor).
  // They need a real click, so nothing automated can start a session with them.
  // how.byItself: its time has come (schedule.js); then it opens in the background and never with those options.
  function runLauncher(l, how) {
    const byItself = !!(how && how.byItself);
    let lo = null,
      strict = (l.cmd || "").trim();
    if ((l.kind || "claude") === "claude") {
      const p = parseLauncherOptions(l.cmd);
      const bad = p.error || launcherStartProblem(l, p) || validatePrompt(l.prompt);
      if (bad) {
        toast("Launcher not started: " + bad);
        return null;
      }
      strict = p.strict;
      if (p.skip || p.dirs.length) {
        if (byItself || !(navigator.userActivation && navigator.userActivation.isActive)) {
          toast("Launcher not started: --dangerously-skip-permissions and --add-dir need a click on the launcher");
          return null;
        }
        lo = {
          name: l.name || "",
          folder: l.folder || "",
          opts: l.cmd || "",
          seal: p.skip ? l.ackSkipPermissionsSeal : "",
        };
      }
    }
    const cwd = (l.folder || "").trim() || "";
    const name = (l.name || "").trim();
    const accountFor = accountAgent(l),
      account = (l.account || "").trim();
    const bad = accountProblem(l);
    if (bad) {
      toast("Launcher not started: " + bad);
      return null;
    }
    let t;
    const NT = byItself
      ? (kind, opts) => newTab(kind, { ...opts, background: true, byItself: true })
      : window.openNew || newTab; // openNew follows Settings > Layout > "New sessions open as"
    const acc = account ? { account, accountFor } : {};
    if (l.kind === "command" && account)
      // typed by the program itself, so the account is set in the same shell first
      t = NT("shell", { cwd, name, typed: l.cmd.trim(), ...acc });
    else if (l.kind === "command" && (l.cmd || "").trim())
      t = NT("shell", {
        cwd,
        name,
        cmd: Os.mac ? l.cmd.trim() : "powershell.exe -NoLogo -NoExit -EncodedCommand " + b64(l.cmd.trim()),
      });
    else if (l.kind === "shell") t = NT("shell", { cwd, name });
    else {
      const args = (strict + ((l.prompt || "").trim() ? " " + psq(l.prompt.trim()) : "")).trim();
      t = NT("claude", { cwd, name, args, lopts: lo, ...acc });
    }
    if (t && (l.group || "").trim() && window.groupSession) groupSession(t, l.group.trim());
    if (t && window.StyleBoot) StyleBoot.launched(t, l);
    return t;
  }
  window.runLauncher = runLauncher;
  function accountProblem(l) {
    const account = (l.account || "").trim();
    if (!account) return "";
    // never the usual account instead
    if (!accountAgent(l))
      return "it has an account folder, but it does not start claude or codex. Change the command, or empty Account folder.";
    if (!/^~[\\/]/.test(account) && !isLocalDrivePath(account))
      return "the account folder must be a full folder path on this computer";
    // named as an account folder, Claude can look for another sign-in than its usual one and ask to sign in again
    if (/[\\/]\.(claude|codex)[\\/]*$/.test(account))
      return "that is the folder of your usual account. Leave Account folder empty to use it.";
    return "";
  }
  // what keeps a launcher from starting, "" = nothing; for one that an agent suggests
  window.launcherProblem = l => {
    if ((l.kind || "claude") === "claude") {
      const p = parseLauncherOptions(l.cmd),
        bad = p.error || launcherStartProblem(l, p) || validatePrompt(l.prompt);
      if (bad) return bad;
    }
    return accountProblem(l);
  };
  // which agent's account folder a launcher can have: null = none
  function accountAgent(l) {
    if ((l.kind || "claude") === "claude") return "claude";
    const m = l.kind === "command" && /^\s*(claude|codex)(\s|$)/.exec(l.cmd || "");
    return m ? m[1] : null;
  }

  // + menu: your launchers right under the two built-ins
  window.plusMenu = function (anchor) {
    const m = $("#menu");
    m.textContent = "";
    const add = (l, fn, icon) => {
      const d = el("div", "", l);
      if (icon) d.dataset.icon = icon;
      d.onclick = () => {
        m.classList.remove("on");
        fn();
      };
      m.appendChild(d);
    };
    add("New Claude session", () => run("newClaudeTab"), "claude");
    add("Claude with another account…", askAccount, "claude");
    add("New shell", () => run("newTab"), "term");
    add("Machines…", () => Machines.openPanel(), "machine");
    list = load();
    if (list.length) m.appendChild(el("div", "msep"));
    for (const l of list) {
      add(
        l.name || "Untitled launcher",
        () => runLauncher(l),
        (l.kind || "claude") === "claude" ? "claude" : l.kind === "command" ? "play" : "term",
      );
      if ((l.kind || "claude") === "claude" && parseLauncherOptions(l.cmd).skip) {
        const b = el("span", "skipb", "skips permissions");
        b.title = "Claude runs commands and edits files without asking you";
        m.lastChild.appendChild(b);
      }
    }
    m.appendChild(el("div", "msep"));
    add("Edit launchers…", () => openSettings("launch"), "gear");
    add("Command palette…", openPalette, "search");
    const r = anchor.getBoundingClientRect();
    m.style.left = Math.max(4, Math.min(r.left, innerWidth - 240)) + "px";
    m.style.bottom = "";
    m.style.top = Math.min(r.bottom + 4, innerHeight - 200) + "px";
    if (r.top > innerHeight / 2) {
      m.style.top = "";
      m.style.bottom = innerHeight - r.top + 4 + "px";
    }
    m.classList.add("on");
    if (window.event && window.event.stopPropagation) window.event.stopPropagation();
  };

  // settings page
  settingsSections.splice(
    settingsSections.findIndex(s => s[0] === "keys"),
    0,
    ["launch", "Launchers"],
  );
  function field(label, ph, val, fn, wide) {
    const w = el("label", "lf" + (wide ? " wide" : ""));
    w.append(el("span", "", label));
    const i = document.createElement("input");
    i.type = "text";
    i.placeholder = ph || "";
    i.value = val || "";
    i.spellcheck = false;
    i.oninput = () => fn(i.value);
    i.onkeydown = e => e.stopPropagation();
    w.append(i);
    return w;
  }
  // "Choose…" beside a folder field: the system's own folder dialog (app/StartHost.cs); its answer comes back as startFolder
  let picking = null;
  function folderField(label, ph, val, fn) {
    const w = field(label, ph, val, fn, true),
      input = w.lastChild,
      line = el("div", "lpick"),
      b = el("button", "pill", "Choose…");
    b.type = "button";
    b.setAttribute("aria-label", "Choose: " + label);
    b.onclick = e => {
      e.preventDefault();
      picking = path => {
        input.value = path;
        input.dispatchEvent(new Event("input", { bubbles: true })); // as if it was typed
        b.focus();
      };
      J({ t: "start", op: "pick", path: input.value, go: "launchPick" });
    };
    w.append(line);
    line.append(input, b);
    return w;
  }

  /* ---------- another account: a name is all it takes; the folder is made by app/StartHost.cs ---------- */
  const ACCOUNT_NAME = /^[a-z0-9][a-z0-9-]{0,29}$/;
  let making = null;
  // makes the folder, keeps a launcher for it and opens it; done("") or done(what is wrong)
  function openAccount(agent, typed, done) {
    const n = String(typed).trim().toLowerCase().replace(/\s+/g, "-");
    if (!ACCOUNT_NAME.test(n)) return done("Type a short name with letters, digits or -, for example work.");
    const mine = o => {
        clearTimeout(wait);
        making = null;
        if (!o || !o.ok) return done("The folder for this account could not be made. Try another name.");
        done("");
        const dir = active && !active.machine && isLocalDrivePath(active.cwd || "") ? active.cwd : "",
          l = {
            name: (agent === "codex" ? "Codex " : "Claude ") + n,
            folder: dir,
            kind: agent === "codex" ? "command" : "claude",
            cmd: agent === "codex" ? "codex" : "",
            prompt: "",
            group: "",
            account: String(o.path),
          },
          old = load().find(x => x.account === l.account && accountAgent(x) === agent);
        if (!old) addLauncher(l);
        closeOverlays();
        // one with its own command or first message is not what was asked for here: the account opens plain
        const plain = old && (old.cmd || "").trim() === l.cmd && !(old.prompt || "").trim();
        if (runLauncher(plain ? old : l))
          toast(
            old ? "Opened with this account." : "Sign in here once. From now on it is in the + menu: " + l.name,
            "ok",
          );
      },
      wait = setTimeout(() => making === mine && mine(null), SEAL_ANSWER_MS);
    making = mine;
    J({ t: "start", op: "account", agent, name: n, go: "launchAccount" });
  }
  // the + menu and the command palette: one question, the name
  function askAccount() {
    ask("Name for the other Claude account, for example work", "", v =>
      openAccount("claude", v, problem => problem && toast(problem, "err")),
    );
  }
  window.anotherAccount = askAccount;
  function accountRow() {
    const w = el("div", "lc lacc"),
      line = el("div", "lpick"),
      who = document.createElement("select"),
      name = document.createElement("input"),
      go = el("button", "pill go", "Create and sign in"),
      err = el("div", "lerr");
    for (const [v, t] of [
      ["claude", "Claude Code"],
      ["codex", "Codex"],
    ]) {
      const o = document.createElement("option");
      o.value = v;
      o.textContent = t;
      who.append(o);
    }
    who.setAttribute("aria-label", "Agent of the new account");
    name.type = "text";
    name.maxLength = 30;
    name.placeholder = "Name, e.g. work";
    name.setAttribute("aria-label", "Name of the new account");
    name.spellcheck = false;
    err.setAttribute("role", "alert");
    go.type = "button";
    go.onclick = () => {
      err.textContent = "";
      go.disabled = true;
      openAccount(who.value, name.value, problem => {
        go.disabled = false;
        err.textContent = problem;
        if (problem) name.focus();
      });
    };
    name.onkeydown = e => {
      e.stopPropagation();
      if (e.key === "Enter") go.click();
    };
    line.append(who, name, go);
    w.append(
      el("b", "", "Use another account"),
      el(
        "p",
        "lhint",
        "For example one for work and one for yourself, side by side. Give it a name and sign in once: it becomes a launcher in the + menu. It starts with its own settings, plugins and MCP servers. Your usual account stays as it is.",
      ),
      line,
      err,
    );
    return w;
  }
  // also for a launcher that an agent suggested and the user accepted
  function addLauncher(l) {
    list = load();
    list.push({
      id: Date.now() + list.length,
      name: "",
      folder: "",
      kind: "claude",
      cmd: "",
      prompt: "",
      group: "",
      ...l,
    });
    save();
    if (window.settingsRefresh) settingsRefresh();
  }
  window.addLauncher = addLauncher;

  // one launcher is open at a time, the others show one row: name, type and folder
  let openId = null;
  function showOpen(box) {
    for (const c of box.querySelectorAll(".lc[data-id]")) {
      const on = c.dataset.id === String(openId);
      c.classList.toggle("open", on);
      c.querySelector(".ltog").setAttribute("aria-expanded", on);
      c.querySelector(".lg").hidden = !on;
    }
  }
  function editor(l, i, box) {
    const c = el("div", "lc");
    c.dataset.id = l.id;
    const head = el("div", "lh");
    const tog = el("button", "ltog"),
      mark = el("span", "lmark"),
      words = el("span", "lwords"),
      title = el("b", "", l.name || "New launcher"),
      about = el("small"),
      next = el("small", "lnext");
    next.hidden = true;
    tog.type = "button";
    mark.innerHTML = svg("right");
    mark.setAttribute("aria-hidden", "true");
    words.append(title, about, next);
    tog.append(mark, words);
    tog.onclick = () => {
      openId = openId === l.id ? null : l.id;
      showOpen(box);
      if (openId === l.id) c.scrollIntoView({ block: "nearest" });
    };
    head.append(tog);
    const go = el("button", "pill", "Run now");
    go.onclick = () => runLauncher(l);
    const del = el("button", "pill danger", "Delete");
    del.onclick = () => {
      if (del.dataset.sure) {
        list.splice(i, 1);
        save();
        scheduleGone(l);
        render(box);
      } else {
        del.dataset.sure = "1";
        del.textContent = "Sure?";
        setTimeout(() => {
          del.dataset.sure = "";
          del.textContent = "Delete";
        }, 3000);
      }
    };
    head.append(go, del);
    const grid = el("div", "lg");
    const sel = document.createElement("select");
    for (const [v, t] of KINDS) {
      const o = document.createElement("option");
      o.value = v;
      o.textContent = t;
      if (v === (l.kind || "claude")) o.selected = true;
      sel.appendChild(o);
    }
    const kw = el("label", "lf");
    kw.append(el("span", "", "Type"), sel);
    // any change to what the seal covers (name, type, folder, options) removes it
    const unseal = () => {
      if (l.ackSkipPermissionsSeal || l.ackSkipPermissions) {
        delete l.ackSkipPermissionsSeal;
        delete l.ackSkipPermissions;
      }
    };
    grid.append(
      field("Name", "e.g. My project", l.name, v => {
        l.name = v;
        unseal();
        title.textContent = v || "New launcher";
        save();
        check();
      }),
      kw,
      folderField("Folder", osT("e.g. C:\\code\\my-project  (empty = home)"), l.folder, v => {
        l.folder = v;
        unseal();
        save();
        check();
      }),
    );
    const err = el("div", "lerr");
    err.setAttribute("role", "alert");
    err.style.cssText = "color:var(--bad);font-size:12px;min-height:0;grid-column:1/-1";
    const hint = el("div", "lhint", LAUNCHER_ALLOWED_HINT);
    hint.style.cssText = "color:var(--muted);font-size:11.5px;grid-column:1/-1;line-height:1.4";
    // skipping permissions: a warning and "I understand", which is a seal the window makes for this exact launcher
    const warn = el("div", "lwarn");
    warn.setAttribute("role", "note");
    const wt = el("b", "", SKIP_WARNING),
      ws = el("div", "lsafer", SKIP_SAFER),
      ack = el("label", "lack"),
      cb = document.createElement("input");
    cb.type = "checkbox";
    ack.append(cb, el("span", "", "I understand"));
    warn.append(wt, ws, ack);
    cb.onchange = () => {
      if (!cb.checked) {
        unseal();
        save();
        check();
        return;
      }
      cb.disabled = true;
      requestSeal(l).then(s => {
        cb.disabled = false;
        if (s) {
          l.ackSkipPermissionsSeal = s;
          delete l.ackSkipPermissions;
          save();
        } else {
          cb.checked = false;
          toast("Could not save the acknowledgement");
        }
        check();
      });
    };
    const badge = el("span", "skipb", "skips permissions");
    badge.title = "Claude runs commands and edits files in sessions from this launcher without asking you";
    head.insertBefore(badge, go);
    const check = () => {
      const claude = (l.kind || "claude") === "claude",
        p = claude ? parseLauncherOptions(l.cmd) : { error: "", skip: false, dirs: [] };
      err.textContent = claude ? p.error || launcherStartProblem(l, p) || validatePrompt(l.prompt) : "";
      warn.style.display = claude && p.skip && !p.error ? "" : "none";
      badge.style.display = claude && p.skip && !p.error ? "" : "none";
      hint.style.display = claude ? "" : "none";
      cb.checked = !!l.ackSkipPermissionsSeal;
      const kind = KINDS.find(x => x[0] === (l.kind || "claude"));
      about.textContent = err.textContent
        ? "Cannot start yet: open it to see why"
        : [kind && kind[1], l.folder || "Home folder"].filter(Boolean).join(" · ");
      about.classList.toggle("bad", !!err.textContent);
    };
    const cmd = field(
        "",
        "",
        l.cmd,
        v => {
          l.cmd = v;
          unseal();
          save();
          syncAccount();
          check();
        },
        true,
      ),
      pr = field(
        "First message (optional)",
        "Sent to Claude when the session starts",
        l.prompt,
        v => {
          l.prompt = v;
          save();
          check();
        },
        true,
      );
    const grp = field(
      "Group (optional)",
      "Sessions from this launcher land in this group",
      l.group,
      v => {
        l.group = v;
        save();
      },
      true,
    );
    const acc = folderField("Account folder (optional)", "", l.account, v => {
      l.account = v;
      save();
      check();
    });
    const accHint = el(
      "div",
      "lhint",
      'Empty = your usual account. For a new one, use "Use another account" below. Settings, sign-in and conversations of that account are kept in the folder.',
    );
    accHint.style.cssText = hint.style.cssText;
    const syncAccount = () => {
      const who = accountAgent(l);
      // also shown when the command no longer fits, so the folder can be emptied
      acc.style.display = accHint.style.display = who || (l.account || "").trim() ? "" : "none";
      acc.querySelector("input").placeholder =
        "e.g. ~" + (Os.mac ? "/" : "\\") + (who === "codex" ? ".codex-work" : ".claude-work");
    };
    const sync = () => {
      const k = sel.value;
      if (k !== (l.kind || "claude")) unseal();
      l.kind = k;
      save();
      cmd.firstChild.textContent = k === "command" ? "Command to run" : "Claude options (optional)";
      cmd.lastChild.placeholder =
        k === "command" ? "e.g. npm run dev" : osT('e.g. --model opus --add-dir "C:\\code\\shared"');
      cmd.style.display = k === "shell" ? "none" : "";
      pr.style.display = k === "claude" ? "" : "none";
      syncAccount();
      check();
    };
    sel.onchange = sync;
    grid.append(cmd, hint, err, warn, pr, acc, accHint, grp, scheduleSlot(l, next));
    // after the field saved it
    for (const kind of ["input", "change"])
      grid.addEventListener(kind, e => e.target.closest(".lsched") || scheduleTouched(l));
    sync();
    c.append(head, grid);
    return c;
  }
  // the seal is made by app/LauncherSeal.cs, for this user account and this exact launcher
  let sealRid = 0;
  const sealWait = {};
  function requestSeal(l) {
    const rid = ++sealRid;
    return new Promise(res => {
      sealWait[rid] = res;
      J({ t: "lseal", rid, name: l.name || "", kind: l.kind || "claude", folder: l.folder || "", opts: l.cmd || "" });
      setTimeout(() => {
        if (sealWait[rid]) {
          delete sealWait[rid];
          res(null);
        }
      }, SEAL_ANSWER_MS);
    });
  }
  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "lseal") {
      const f = sealWait[o.rid];
      if (f) {
        delete sealWait[o.rid];
        f(typeof o.seal === "string" && o.seal ? o.seal : null);
      }
      return;
    }
    if (o && o.t === "startFolder" && o.go === "launchPick") {
      const f = picking;
      picking = null;
      if (f && o.ok && !o.cancelled) f(String(o.path));
      return;
    }
    if (o && o.t === "startFolder" && o.go === "launchAccount") return void (making && making(o));
    return route0.apply(this, arguments);
  };
  const lcss = document.createElement("style");
  lcss.textContent = `
.skipb{display:inline-flex;align-items:center;flex:none;padding:1px 6px;border-radius:9px;background:var(--bad);color:#1b1b1b;font:600 10px/1.5 Inter,sans-serif;letter-spacing:.02em;white-space:nowrap}
.lc .lh .skipb{margin-left:8px;margin-right:auto}
.lwarn{grid-column:1/-1;box-sizing:border-box;min-width:0;border:1px solid var(--bad);background:color-mix(in srgb,var(--bad) 12%,transparent);border-radius:8px;padding:8px 10px;font-size:12.5px;line-height:1.45}
.lwarn b{display:block;color:#f0a0a6}.lwarn .lsafer{color:var(--muted);margin-top:3px;font-size:11.5px}
.lwarn .lack{display:flex;align-items:center;gap:7px;margin-top:7px;cursor:pointer;font-weight:600}.lwarn .lack input{width:16px;height:16px;accent-color:var(--bad)}
#menu .skipb{margin-left:auto;font-size:9px}
#cards .card .skipb{font-size:9px;padding:0 5px}#cards .card .b .skipb{margin-right:5px;vertical-align:1px}
body.tabs-top #cards .card:has(.skipb) .a{min-width:0}body.tabs-top #cards .card:has(.skipb) .a>span:first-child{min-width:0;overflow:hidden;text-overflow:ellipsis}
.chip.skipchip{background:var(--bad);color:#1b1b1b;font-weight:600}
#set .lpick{display:flex;gap:8px;align-items:stretch}#set .lpick input{flex:1;min-width:0}#set .lpick .pill{flex:none}
#set .lacc{display:flex;flex-direction:column;gap:8px}#set .lacc b{font-size:13px}#set .lacc .lhint{margin:0;color:var(--muted);font-size:11.5px;line-height:1.4}#set .lacc .lerr{color:var(--bad);font-size:12px}
#set .lacc select,#set .lacc input{background:var(--bg);color:var(--fg);border:1px solid var(--line2);border-radius:6px;padding:7px 9px;font:13px Inter,sans-serif}
@media(max-width:560px){#set .lacc .lpick{flex-wrap:wrap}#set .lacc .lpick input{flex-basis:100%;order:-1}}
#set .lg{grid-template-columns:minmax(0,1fr) minmax(0,1fr)}#set .lc .lf{min-width:0}#set .lc .lf input,#set .lc .lf select{min-width:0;width:100%;box-sizing:border-box}`;
  document.head.appendChild(lcss);
  // Sessions that skip permissions or have extra folders get a badge and a status bar chip. The window or the session host
  // says so, never the page itself, so a refused start does not show it.
  const accountLine = t => "Account folder: " + t.account;
  function markAccount(id, dir) {
    const t = byId[id];
    if (!t || typeof dir !== "string" || !dir) return;
    t.account = cleanText(dir, 300);
    drawCards();
    if (t === active) drawStatus();
  }
  const route1 = window.route;
  window.route = function (o) {
    const r = route1.apply(this, arguments);
    if (o && o.t === "started") markAccount(o.id, o.account);
    // a window that connects to running sessions reads it from the saved tabs
    if (o && o.t === "sessions") for (const s of o.saved || []) markAccount(s.id, s.account);
    return r;
  };
  const lineFor = t =>
    (t.skipPerms
      ? "Claude runs commands and edits files in this session without asking you (--dangerously-skip-permissions)."
      : "") +
    (t.ldirs && t.ldirs.length ? (t.skipPerms ? "\n" : "") + "Extra folders (--add-dir): " + t.ldirs.join(", ") : "");
  const dc0 = window.drawCards;
  window.drawCards = function () {
    const r = dc0.apply(this, arguments);
    const strip = document.body.classList.contains("tabs-top");
    for (const c of document.querySelectorAll("#cards .card[data-id]")) {
      const t = byId[+c.dataset.id];
      if (!t || !t.skipPerms || c.querySelector(".skipb")) continue;
      const b = el("span", "skipb", "skips permissions");
      b.title = lineFor(t);
      const sub = !strip && c.querySelector(".b"),
        a = c.querySelector(".a") || c; // on the folder line in the panel, so the title stays readable
      if (sub) sub.prepend(b);
      else {
        const st = a.querySelector(".st");
        if (st) a.insertBefore(b, st);
        else a.appendChild(b);
      }
    }
    for (const c of document.querySelectorAll("#cards .card[data-id]")) {
      const t = byId[+c.dataset.id];
      if (t && t.account && !c.title.includes(accountLine(t))) c.title += (c.title ? "\n" : "") + accountLine(t);
    }
    return r;
  };
  const ds0 = window.drawStatus;
  window.drawStatus = function () {
    const r = ds0.apply(this, arguments);
    const c = $("#chips");
    if (c && active && (active.skipPerms || (active.ldirs && active.ldirs.length))) {
      const b = el(
        "button",
        "chip" + (active.skipPerms ? " skipchip" : ""),
        active.skipPerms
          ? "skips permissions"
          : "+" + active.ldirs.length + " folder" + (active.ldirs.length > 1 ? "s" : ""),
      );
      b.id = "cSkip";
      b.title = lineFor(active);
      c.prepend(b);
    }
    if (c && active && active.account) {
      const leafName = active.account.split(/[\\/]/).filter(Boolean).pop() || active.account;
      const a = el("button", "chip", "account " + leafName);
      a.id = "cAccount";
      a.title = accountLine(active);
      a.onclick = () => toast(accountLine(active));
      c.prepend(a);
    }
    return r;
  };
  window.markLauncherSession = function (t, o) {
    if (!t || !o) return;
    t.skipPerms = o.skip === true;
    t.ldirs = Array.isArray(o.dirs)
      ? o.dirs
          .filter(x => typeof x === "string")
          .map(x => cleanText(x, 300))
          .slice(0, LAUNCHER_MAX_DIRS)
      : [];
    drawCards();
    if (t === active) drawStatus();
  };
  function render(box) {
    box.textContent = "";
    list = load();
    if (!list.length)
      box.append(
        el(
          "p",
          "note",
          "No launchers yet. A launcher starts a Claude session, a shell or any command in a folder you choose with one click from the + menu.",
        ),
      );
    box.append(schedulePause());
    list.forEach((l, i) => box.append(editor(l, i, box)));
    const add = el("button", "pill", "+ Add launcher");
    add.onclick = () => {
      openId = Date.now();
      list.push({ id: openId, name: "", folder: "", kind: "claude", cmd: "", prompt: "", group: "" });
      save();
      render(box);
      const name = box.querySelector(".lc.open input");
      if (name) name.focus();
    };
    box.append(add, accountRow());
    if (window.claudeKeepRow) box.append(claudeKeepRow());
    showOpen(box);
  }
  settingsPages.launch = () => {
    const b = el("div");
    b.append(el("h3", "", "Launchers"));
    const box = el("div", "lbox");
    render(box);
    b.append(box);
    return b;
  };
})();
