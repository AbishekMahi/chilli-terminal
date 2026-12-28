/* The watcher (a Claude session that steers others), the page part. Rules and grants live in the window (app\WatcherCore.cs,
   app\Watcher.cs); this file only shows things and passes the user's clicks on:
   - "Start watcher" (Settings > System, palette): a guided brief form with 3 templates, scope, folders, autonomy, limits,
     quiet hours, dry run, the never-allowed list; a consent dialog (one-time ticket); then a new Claude tab gets the brief.
   - the status-bar chip "Watcher: name (state)" and the panel (state, limits, live action log without text, Stop /
     Pause / Resume / +2 h, the final summary)
   - the user's Approve / Deny box for an escalated question
   - every session's state (idle / busy / asking / ended) and the Claude 5-hour usage, pushed to the window
   - "stop" typed by the user in a watcher tab stops it
   - the palette command "Save the current prompt as a test sample" */
(function () {
  "use strict";
  const el = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x != null) e.textContent = x;
    return e;
  };
  const CLICK_GUARD_MS = 500;
  const KEY_GUARD_MS = 1500; // the button of a suggested form takes a key only after a pause
  let LIST = [],
    ACTIVE = false,
    AUTOW = 0;
  const B = () =>
    window.WatcherBrief
      ? Promise.resolve(window.WatcherBrief)
      : loadScript("watcher-brief.js").then(() => window.WatcherBrief);
  const css = el("style");
  css.textContent = `#wov{position:fixed;inset:0;background:color-mix(in srgb,var(--bg) 55%,transparent);z-index:60;display:flex;align-items:center;justify-content:center}
#wov .wb{background:var(--panel);border:1px solid var(--line2);border-radius:10px;width:min(760px,96vw);max-height:92vh;overflow:auto;padding:16px;color:var(--fg);font:13px/1.5 Inter,sans-serif;outline:0;box-shadow:0 18px 50px var(--shade)}
#wov h3{margin:0 0 8px;font:600 15px Inter,sans-serif;color:var(--fg)}#wov label{display:block;margin:12px 0 4px;font-weight:600}#wov small{color:var(--muted);font-weight:400}
#wov textarea,#wov input[type=text],#wov input[type=number],#wov select{width:100%;box-sizing:border-box;background:var(--bg);color:var(--fg);border:1px solid var(--line2);border-radius:6px;padding:6px;font:12px "JetBrains Mono",monospace}
#wov textarea{min-height:44px;resize:vertical}#wov .wrow{display:flex;gap:12px;flex-wrap:wrap}#wov .wrow>div{flex:1;min-width:150px}
#wov .ck{display:flex;gap:8px;align-items:flex-start;margin:0;min-height:24px;font-weight:400}#wov .ck input{accent-color:var(--accent);margin-top:4px;flex:none}#wov .warn{color:var(--work);margin:8px 0}#wov .btns{display:flex;gap:8px;justify-content:flex-end;margin-top:12px;position:sticky;bottom:-16px;background:var(--panel);padding:8px 0}
#wov button{background:transparent;color:var(--fg);border:1px solid var(--line2);border-radius:6px;padding:6px 12px;cursor:pointer}#wov button.go{background:linear-gradient(90deg,var(--accent),var(--accent2));border-color:transparent;color:var(--bg);font-weight:600}
#wov .log{font:11px "JetBrains Mono",monospace;background:var(--bg);border:1px solid var(--line);border-radius:6px;padding:6px;max-height:220px;overflow:auto;white-space:pre-wrap}
#wov .tasks{display:block;max-height:260px;overflow:auto}#wov .tk{display:block;padding:4px 0;border-bottom:1px solid var(--line);overflow-wrap:anywhere}#wov .tk small{display:block;margin:0 0 0 58px}#wov .tk .tst{display:inline-block;width:52px;margin-right:6px;font-size:11px;color:var(--muted)}#wov .tk.doing .tst{color:var(--work)}#wov .tk.done .tst{color:var(--ok)}#wov .tk.blocked .tst{color:var(--bad)}
#wov .wcard{display:block;border:1px solid var(--line2);border-radius:8px;padding:12px;margin:8px 0}#wov .wcard>div,#wov .wcard>b{display:block;margin:4px 0;overflow-wrap:anywhere}#wov .wcard>.btns{display:flex;flex-wrap:wrap;align-items:center;justify-content:flex-start}#wov button.danger{border-color:var(--bad);color:var(--bad)}#cWat{background:color-mix(in srgb,#a77bff 22%,var(--bar));color:var(--fg);font-weight:600}#cWat.none,#cWat .s{display:none}@media (max-width:700px){#cWat .l{display:none}#cWat .s{display:inline}}
@media (max-width:700px){#wov .wrow{flex-direction:column}}`;
  document.head.appendChild(css);

  /* ---------- chip + panel ---------- */
  const chip = el("button", "chip none");
  chip.id = "cWat";
  const chipL = el("span", "l"),
    chipS = el("span", "s", "Watcher");
  chip.append(chipL, chipS);
  chip.onclick = () => panel();
  {
    const st = $("#cUiA");
    if (st) st.after(chip);
    else {
      const s = $("#status");
      if (s) s.prepend(chip);
    }
  }
  function drawChip() {
    const live = LIST.filter(w => ["active", "paused", "starting", "saved"].includes(w.info.state));
    chip.classList.toggle("none", !live.length);
    if (live.length) {
      const w = live[0].info;
      chipL.textContent =
        "Watcher: " +
        w.name +
        " (" +
        (w.state === "saved"
          ? "click to resume"
          : w.state === "paused"
            ? w.resumesItself
              ? "waiting for the usage reset"
              : "paused"
            : w.dryRun
              ? "dry run"
              : w.state) +
        ", " +
        (w.scope === "all"
          ? "all sessions"
          : w.sessions.length
            ? many(w.sessions.length, "session")
            : "its own workers") +
        (w.workers.length ? " + " + many(w.workers.length, "worker") : "") +
        (w.tasksTotal ? ", " + (w.tasksTotal - w.tasksOpen) + "/" + w.tasksTotal + " tasks" : "") +
        (w.needsYou ? ", needs you: " + w.needsYou : "") +
        ")" +
        (live.length > 1 ? " +" + (live.length - 1) : "");
      chip.title = chipL.textContent + ". Open the watcher panel: stop, pause, what it did";
      chip.setAttribute("aria-label", chip.title);
    }
  }
  const many = (n, w) => n + " " + w + (n === 1 ? "" : "s"),
    span = m => (m < 60 ? m + " min" : Math.floor(m / 60) + " h" + (m % 60 ? " " + (m % 60) + " min" : ""));
  // the names of the four levels, in the form, the panel and the last question before the start (codes: report, safe, unattended, trusted)
  const AUTN = {
    report: "only reports",
    safe: "allows safe steps",
    trusted: "allows almost everything (best effort)",
    unattended: "works on its own",
  };
  let escKey = null;
  const dropEsc = () => {
    if (escKey) document.removeEventListener("keydown", escKey, true);
    escKey = null;
  };
  function close() {
    dropEsc();
    const o = $("#wov");
    if (!o) return;
    const f = o.contains(document.activeElement);
    o.remove();
    if (f && active && active.term) termFocus();
  }
  function overlay() {
    dropEsc();
    const was = $("#wov");
    if (was) was.remove();
    const o = el("div");
    o.id = "wov";
    const b = el("div", "wb");
    b.tabIndex = -1;
    b.setAttribute("role", "dialog");
    b.setAttribute("aria-modal", "true");
    b.setAttribute("aria-label", "Watcher");
    o.append(b);
    setTimeout(() => {
      if (b.isConnected && !b.contains(document.activeElement)) b.focus({ preventScroll: true });
    }, 0);
    o.onclick = e => {
      if (e.target === o) close();
    };
    document.body.append(o);
    escKey = e => {
      if (e.key === "Escape") return close();
      if (e.key !== "Tab" || $("#cfm")) return; // Tab stays in the window
      const f = [...b.querySelectorAll("button,input,select,textarea")].filter(x => !x.disabled && x.offsetParent),
        i = f.indexOf(document.activeElement);
      if (f.length && (i < 0 || (e.shiftKey ? i === 0 : i === f.length - 1))) {
        e.preventDefault();
        f[e.shiftKey ? f.length - 1 : 0].focus();
      }
    };
    document.addEventListener("keydown", escKey, true);
    return b;
  }
  const nameOf = id => (byId[id] ? tabTitle(byId[id]) : "session " + id);
  function panel() {
    const old = $("#wov .wb"),
      top = old ? old.scrollTop : 0;
    if (old)
      setTimeout(() => {
        const n = $("#wov .wb");
        if (n) n.scrollTop = top;
      }, 0);
    const b = overlay();
    b.append(el("h3", "", "Watcher panel"));
    if (!LIST.length)
      b.append(
        el(
          "p",
          "",
          "No watcher yet. A watcher is one Claude session that steers your other sessions by rules you write.",
        ),
      );
    for (const x of LIST.slice().reverse()) {
      const w = x.info,
        c = el("div", "wcard");
      c.append(el("b", "", w.name + "  (" + w.state + (w.reason ? ": " + w.reason : "") + ")"));
      c.append(
        el(
          "div",
          "",
          `Level: ${AUTN[w.autonomy] || w.autonomy}${w.dryRun ? " · dry run" : ""} · steers ${w.scope === "all" ? "all sessions" : w.sessions.map(nameOf).join(", ") || "its own workers"}${w.workers.length ? " · " + many(w.workers.length, "worker") + ": " + w.workers.map(nameOf).join(", ") : ""} · ${w.ops} of ${w.maxOps} actions · ${span(w.minutesLeft)} left${w.quiet ? " · quiet " + w.quiet : ""}`,
        ),
      );
      const r = el("div", "btns");
      r.style.position = "static";
      const btn = (t, a, cls) => {
        const q = el("button", cls || "", t);
        q.onclick = e => {
          if (!e.isTrusted) return;
          J({ t: "watcherCtl", id: w.id, action: a });
        };
        r.append(q);
      };
      if (w.state === "active") {
        btn("Pause", "pause");
        btn("+2 hours", "extend");
        btn("Stop", "stop", "danger");
      }
      if (w.state === "saved") {
        c.append(
          el(
            "div",
            "warn",
            "Level: " +
              (AUTN[w.autonomy] || w.autonomy) +
              ". One click gives it its powers back and it goes on with the task list.",
          ),
        );
        btn("Resume", "resume", "go");
        btn("Stop", "stop", "danger");
      }
      if (w.state === "paused") {
        btn("Resume", "resume");
        if (w.resumesItself) btn("Keep paused", "keep");
        btn("Stop", "stop", "danger");
      }
      c.append(r);
      // the questions themselves are in the one "Needs you" list only (docs\\UI-RULES.md): here just how many, and the way there
      if ((x.needs || []).length) {
        const d = el("div", "btns");
        d.style.position = "static";
        const q = el("button", "", 'Open "Needs you"');
        q.onclick = () => {
          close();
          if (window.NeedsYou) NeedsYou.toggle();
        };
        d.append(
          el("span", "", many(w.needsYou, "question") + (w.needsYou === 1 ? " was" : " were") + " left for you."),
          q,
        );
        c.append(d);
      }
      if ((x.tasks || []).length) {
        c.append(el("label", "", "Tasks (" + (w.tasksTotal - w.tasksOpen) + " of " + w.tasksTotal + " finished)"));
        const tl = el("div", "tasks");
        for (const t of x.tasks) {
          const d = el("div", "tk " + t.status);
          d.append(el("span", "tst", t.status), el("span", "ti", t.id + ". " + t.title));
          if (t.doneWhen) d.append(el("small", "", "done when: " + t.doneWhen));
          if (t.note) d.append(el("small", "", t.note));
          tl.append(d);
        }
        c.append(tl);
      }
      if (x.summary) {
        c.append(el("label", "", "Summary" + (x.summaryPath ? " (saved: " + x.summaryPath + ")" : "")));
        c.append(el("div", "log", x.summary));
      }
      c.append(el("label", "", "What it did (newest last)"));
      const lg = el("div", "log", (x.log || []).join("\n") || "Nothing yet");
      c.append(lg);
      b.append(c);
      setTimeout(() => (lg.scrollTop = 1e9), 0);
    }
    const r = el("div", "btns");
    const cl = el("button", "", "Close");
    cl.onclick = close;
    const st = el("button", "go", "Start watcher…");
    st.onclick = () => startForm();
    r.append(cl, st);
    b.append(r);
  }

  // plain words for the policy's reason codes
  function needWhy(r) {
    return (
      {
        "hidden-text": "part of the question was hidden",
        "claude-warning": "Claude warns that it cannot check part of it",
        "no-record": "the question is not in Claude's own record",
        "record-mismatch": "the screen and Claude's own record differ",
        "record-unclear": "Claude's own record is unclear",
        "unusual-call": "an unusual option",
        "no-plain-yes": "no plain Yes to choose",
        "not-alone": "another program runs in that session",
        "code-changed": "the code changed since you last approved running it",
        "owner-only-file": "a file that decides what runs",
        "changes-what-runs": "it can change what runs",
        "folder-change": "it runs something in another folder",
        "report-only": "this watcher only reports",
        "unknown-tool": "a kind of question the watcher may not answer",
        "not-own-worker": "not a worker it started",
        "dotnet-call": osT("it calls Windows functions directly"),
        "shell-syntax": "a combined command",
        "several-lines": "a command of several lines",
        "several-commands": "several commands",
        "not-in-allow-list": "not on the allowed list",
        network: "wants the internet",
        "mcp-tool": "a connected tool",
        "only-the-owner-can-answer": "a login, trust or other question only you can answer (open the session)",
        "watcher-tab-asks": "its own session waits for your answer (open it)",
      }[r] ||
      (/^(git-push|git-destructive|gh-remote|publish|deploy|delete-outside|system|download-run|encoded|secret-files|send-data|elevate|global-install|other-projects)$/.test(
        r,
      )
        ? "on the never-allowed list: "
        : "") + r
    );
  }
  /* ---------- the brief form ---------- */
  // pre = what a session suggested (web/suggest.js): texts and folders only, everything else keeps its default
  function startForm(pre) {
    return B().then(WB => {
      const b = overlay(),
        shown = performance.now();
      let keyAt = shown;
      if (pre)
        b.addEventListener("keydown", e => {
          if (e.key !== "Enter" && e.key !== " ") keyAt = performance.now();
        });
      b.append(el("h3", "", "Start a watcher"));
      if (pre) {
        const n = el(
          "div",
          "warn",
          "Session " +
            pre.by +
            (byId[pre.by] ? ', named "' + String(nameOf(pre.by)).slice(0, 40) + '",' : "") +
            " suggested this. Check every field: nothing starts until you confirm.",
        );
        n.id = "wBy";
        b.append(n);
      }
      b.append(
        el(
          "p",
          "",
          "One Claude session that steers other sessions, decides their permission questions within the rules below and reports back. You can stop it any time (the Watcher chip, or type stop in it).",
        ),
      );
      const f = {};
      const field = (k, label, hint, ta) => {
        const l = el("label", "", label);
        l.append(" ", el("small", "", hint || ""));
        const i = el(ta ? "textarea" : "input");
        if (!ta) i.type = "text";
        i.setAttribute("aria-label", label);
        f[k] = i;
        b.append(l, i);
        return i;
      };
      const tl = el("label", "", "Template");
      const ts = el("select");
      ts.setAttribute("aria-label", "Template");
      ts.append(el("option", "", "(choose a template)"));
      WB.TEMPLATES.forEach((t, i) => {
        const o = el("option", "", t.name);
        o.value = i;
        ts.append(o);
      });
      b.append(tl, ts);
      field("name", "Name", "short, e.g. tickets-12-14");
      for (const [k, label, hint] of WB.FIELDS) field(k, label, hint, true);
      // scope
      const sl = el("label", "", "Sessions it may steer");
      sl.append(" ", el("small", "", "plus the workers it starts"));
      b.append(sl);
      const ss = el("select");
      ss.setAttribute("aria-label", "Sessions it may steer");
      [
        ["all", "All sessions"],
        ["own", "Only the workers it starts"],
        ["group", "A group"],
        ["chosen", "Chosen sessions"],
      ].forEach(([v, t]) => {
        const o = el("option", "", t);
        o.value = v;
        ss.append(o);
      });
      b.append(ss);
      const gs = el("select");
      gs.setAttribute("aria-label", "Group");
      const groups = window.TabList ? TabList.groupNames() : [];
      groups.forEach(g => {
        const o = el("option", "", g);
        o.value = g;
        gs.append(o);
      });
      gs.style.display = "none";
      b.append(gs);
      const cs = el("div");
      cs.style.display = "none";
      const picks = [];
      for (const t of tabs.filter(t => !t.machine)) {
        const l = el("label", "ck"),
          c = el("input");
        c.type = "checkbox";
        c.value = t.id;
        picks.push(c);
        l.append(c, el("span", "", tabTitle(t) + " · " + (t.cwd || "")));
        cs.append(l);
      }
      b.append(cs);
      ss.onchange = () => {
        gs.style.display = ss.value === "group" ? "" : "none";
        cs.style.display = ss.value === "chosen" ? "" : "none";
      };
      const fo = field("folders", "Folders it may touch", "one per line; the watcher starts in the first", true);
      fo.value =
        [...new Set(tabs.map(t => t.cwd).filter(c => isLocalDrivePath(c)))].slice(0, 3).join("\n") ||
        (active && active.cwd) ||
        "";
      // the task list
      const tf = field(
        "tasks",
        "Tasks",
        "optional, one per line:  task | done when   (saved on disk; the watcher keeps it up to date)",
        true,
      );
      tf.placeholder = "Fix the login error | npm test passes";
      // autonomy + limits
      const row = el("div", "wrow");
      const col = (label, node) => {
        node.setAttribute("aria-label", label);
        const d = el("div");
        d.append(el("label", "", label), node);
        row.append(d);
      };
      const au = el("select");
      au.id = "wAut";
      au.setAttribute("aria-label", "What it may decide");
      [
        ["report", "Only reports (default): every yes needs your click; it cannot type tasks"],
        [
          "safe",
          "Allows safe steps: yes by itself to listed reads, tests, edits in the folders, local git; may type tasks",
        ],
        ["unattended", "Works on its own: allows safe steps, answers No to everything else and lists it for you"],
        ["trusted", "Allows almost everything (best effort): all but the never-allowed list; may type tasks"],
      ].forEach(([v, t]) => {
        const o = el("option", "", t);
        o.value = v;
        au.append(o);
      });
      b.append(el("label", "", "What it may decide"), au);
      const tw = el("div", "warn", "");
      b.append(tw);
      const hr = el("input");
      hr.type = "number";
      hr.value = 8;
      hr.min = 1;
      hr.max = 24;
      col("Max hours", hr);
      const mo = el("input");
      mo.type = "number";
      mo.value = 400;
      mo.min = 10;
      mo.max = 5000;
      col("Max actions", mo);
      const qf = el("input");
      qf.type = "text";
      qf.placeholder = "e.g. 02:00-06:00 (optional)";
      col("Quiet hours", qf);
      b.append(row);
      const ow = el("div", "wrow");
      ow.id = "wOwn";
      const wk = el("select");
      wk.id = "wWork";
      wk.setAttribute("aria-label", "Workers at once");
      [
        ["0", "Automatic (free memory" + (AUTOW ? ": " + AUTOW + " now" : "") + ")"],
        ...[1, 2, 3, 4, 5, 6, 7, 8].map(n => ["" + n, "" + n]),
      ].forEach(([v, t]) => {
        const o = el("option", "", t);
        o.value = v;
        wk.append(o);
      });
      const wd = el("div");
      wd.append(el("label", "", "Workers at once"), wk);
      const sd = el("div"),
        sh = el("input"),
        sl2 = el("label", "ck");
      sh.type = "checkbox";
      sl2.append(sh, el("span", "", "Allow two workers in one git folder (they can overwrite each other's work)"));
      sd.append(el("label", "", "Same folder"), sl2);
      ow.append(wd, sd);
      b.append(ow);
      const dl = el("label", "ck"),
        dc = el("input");
      dc.type = "checkbox";
      dl.append(dc, el("span", "", "Dry run: only log what it would do (good for trying a new brief)"));
      b.append(dl);
      const hl = el("label", "", "Never allowed");
      hl.append(" ", el("small", "", "untick only if this watcher really needs it"));
      b.append(hl);
      const hard = [];
      for (const [id, t] of WB.HARD) {
        const l = el("label", "ck"),
          c = el("input");
        c.type = "checkbox";
        c.checked = true;
        c.value = id;
        hard.push(c);
        l.append(c, el("span", "", t));
        b.append(l);
      }
      const AW = {
        report: 'It cannot type tasks into sessions. To hand out work, choose "Allows safe steps".',
        safe: 'It says yes without asking you. The rules that decide are careful but not perfect: reviews found holes in them several times. Use "Only reports" for folders that matter, or stay near the screen.',
        unattended:
          'It types tasks and starts workers without you. It says yes only to the same short list as "Allows safe steps", in workers it started; everything else gets No and goes on your "Needs you" list. The rules are careful but not perfect, so look at the result. Before you leave: open Claude once in each folder (folder trust), and in the watcher\'s session choose "don\'t ask again" for chilli-cli when it asks in the first minute.',
        trusted:
          "This is best effort: the never-allowed list is NOT a security wall against a watcher that was tricked by text it read. You will be asked to type the watcher's name to confirm.",
      };
      // one plain sentence per level: what happens to code the agent changed
      const CODE = {
        report: "The watcher never says yes without your click.",
        safe: "Code changed in this run is tested only after you approve it (files that git ignores are not noticed). You are also asked before a file that decides what runs (package.json, scripts, build settings) is changed.",
        trusted: osT("Changed code can run on this PC without you seeing it first. Use a project you have a copy of."),
        unattended: osT(
          "Changed code can run on this PC without you seeing it first. Use a project you have a copy of.",
        ),
      };
      const ak = el("label", "ck"),
        ac = el("input");
      ac.type = "checkbox";
      ac.id = "wAck";
      ak.append(ac, el("span", "", "I understand: " + CODE.unattended));
      b.append(ak);
      au.onchange = () => {
        const u = au.value === "unattended";
        tw.textContent = (AW[au.value] || "") + (CODE[au.value] ? " " + CODE[au.value] : "");
        ak.style.display = u ? "" : "none";
        ac.checked = false;
        ow.style.display = u ? "" : "none";
        hr.max = u ? 72 : 24;
        mo.max = u ? 20000 : 5000;
        if (!u && +hr.value > 24) hr.value = 24;
        if (!u && +mo.value > 5000) mo.value = 5000;
        if (u && mo.value === "400") mo.value = 2000;
        if (u && ss.value === "all") {
          ss.value = "own";
          ss.onchange();
        }
      };
      au.value = "report";
      au.onchange();
      ts.onchange = () => {
        const t = WB.TEMPLATES[+ts.value];
        if (!t) return;
        for (const [k] of WB.FIELDS) f[k].value = t[k] || "";
        hr.value = t.hours;
        au.onchange();
        if (!f.name.value) f.name.value = t.id;
      };
      if (pre) {
        // a template gives texts only: its hours are not taken
        const t = WB.TEMPLATES[pre.template - 1];
        if (t) {
          ts.value = String(pre.template - 1);
          for (const [k] of WB.FIELDS) f[k].value = t[k] || "";
        }
        for (const [k] of WB.FIELDS) if (pre.texts[k]) f[k].value = pre.texts[k];
        f.name.value = pre.name;
        tf.value = pre.tasks || "";
        if (pre.folders.length) fo.value = pre.folders.join("\n");
      }
      // the user's click for git in these folders is part of the form (git-trust.js); not needed to start
      const gt = el("div");
      gt.id = "wGit";
      b.append(gt);
      if (window.gitTrustForm) {
        const g = gitTrustForm(gt, () =>
            au.value === "safe"
              ? fo.value
                  .split(/\r?\n/)
                  .map(x => x.trim())
                  .filter(isLocalDrivePath)
              : [],
          ),
          a0 = au.onchange;
        au.onchange = () => {
          a0();
          g.ask();
        };
        fo.onchange = () => g.ask();
      }
      const r = el("div", "btns");
      const cn = el("button", "", "Cancel");
      cn.onclick = close;
      const go = el("button", "go", "Start watcher…");
      r.append(cn, go);
      b.append(r);
      go.onclick = e => {
        // a form that opened by itself: a click meant for something else does not count
        if (!e.isTrusted || (pre && performance.now() - shown < CLICK_GUARD_MS)) return;
        if (pre && e.detail === 0 && performance.now() - keyAt < KEY_GUARD_MS) return; // Shift+Tab, Enter meant for a session
        const name = f.name.value.trim(),
          folders = f.folders.value
            .split(/\r?\n/)
            .map(x => x.trim())
            .filter(Boolean);
        if (!name || !f.goal.value.trim() || !f.done.value.trim())
          return toast("Give the watcher a name, a goal and a 'Done when'");
        if (!folders.length || !folders.every(isLocalDrivePath))
          return toast(osT("Give at least one folder on a local disk (C:\\...)"));
        if (au.value === "unattended" && !ac.checked) {
          ac.focus();
          return toast("Tick the sentence about changed code first");
        }
        let scope = [];
        if (ss.value === "chosen") scope = picks.filter(c => c.checked).map(c => +c.value);
        if (ss.value === "group")
          scope = tabs.filter(t => !t.machine && window.TabList && TabList.groupOf(t) === gs.value).map(t => t.id);
        if ((ss.value === "group" || ss.value === "chosen") && !scope.length)
          return toast("Choose at least one session (or a group with sessions)");
        const tasks = f.tasks.value
          .split(/\r?\n/)
          .map(x => x.trim())
          .filter(Boolean)
          .map(x => {
            const i = x.indexOf("|");
            return i < 0 ? { title: x, check: "" } : { title: x.slice(0, i).trim(), check: x.slice(i + 1).trim() };
          });
        if (tasks.length > 200 || tasks.some(x => !x.title || x.title.length > 300 || x.check.length > 500))
          return toast("Tasks: at most 200 lines, each task up to 300 characters and its check up to 500");
        const own = au.value === "unattended",
          nWork = own ? +wk.value : 0,
          share = own && sh.checked;
        let qFrom = 0,
          qTo = 0;
        const qm = /^(\d{1,2}):(\d{2})\s*-\s*(\d{1,2}):(\d{2})$/.exec(qf.value.trim());
        if (qf.value.trim() && !qm) return toast("Quiet hours like 02:00-06:00");
        if (qm) {
          qFrom = +qm[1] * 60 + +qm[2] + 1;
          qTo = +qm[3] * 60 + +qm[4] + 1;
        }
        const unt = hard.filter(c => !c.checked).map(c => c.value),
          brief = {};
        for (const [k] of WB.FIELDS) brief[k] = f[k].value;
        const scopeText =
          ss.value === "all"
            ? "all sessions"
            : ss.value === "own"
              ? "only the workers it starts"
              : ss.value === "group"
                ? "the group " + gs.value + " (sessions " + scope.join(", ") + ")"
                : "sessions " + scope.join(", ");
        const msg = WB.render(brief, {
          name,
          scope: scopeText,
          folders,
          autonomy: au.value,
          dry: dc.checked,
          hours: +hr.value,
          maxOps: +mo.value,
          quiet: qm ? qf.value.trim() : "",
          unticked: unt,
          workers: nWork,
          share,
        });
        const send = n => {
          const t = newTab("claude", { cwd: folders[0] });
          if (!t || !t.id) return toast("The watcher session could not be opened");
          J({
            t: "watcherStart",
            nonce: n,
            root: t.id,
            name,
            autonomy: au.value,
            ack: au.value === "unattended" && ac.checked,
            dry: dc.checked,
            scopeMode: ss.value === "own" ? "chosen" : ss.value,
            scope,
            tasks,
            workers: nWork,
            share,
            roots: folders,
            unticked: unt,
            hours: +hr.value,
            maxOps: +mo.value,
            quietFrom: qm ? qFrom : undefined,
            quietTo: qm ? qTo : undefined,
            message: msg,
          });
          close();
        };
        uiAgentTicket("watcher", n => {
          const text =
            'Watcher "' +
            name +
            '": ' +
            scopeText +
            ". It " +
            AUTN[au.value] +
            (dc.checked ? ", dry run" : "") +
            ", max " +
            hr.value +
            " h / " +
            mo.value +
            " actions" +
            (unt.length ? ". You UNTICKED: " + unt.join(", ") : "") +
            ". It can type into those Claude sessions, start new ones in your folders and approve permission questions for you within these rules; " +
            (own
              ? "every question outside the rules is answered No and listed for you, up to " +
                (nWork || "an automatic number of") +
                " workers at once, and after a usage pause it goes on by itself"
              : "you get a pop-up for each answer") +
            (pre ? ". Folders it may touch: " + folders.join("; ") : "") +
            ". You can stop it any time. Needs the switches in Settings > System (control, type, answer, read)." +
            (au.value === "trusted" ? ' "Allows almost everything" is best effort: type the name to confirm.' : "");
          if (au.value === "trusted") {
            window.ask("Allows almost everything (best effort): type the watcher name to confirm", "", v => {
              if (String(v).trim() !== name) return toast("Not started: the name did not match");
              choose("Start the watcher?", text, [
                ["Cancel", null],
                ["Start watcher", "go", () => send(n)],
              ]);
            });
            return;
          }
          choose(
            "Start the watcher?",
            text,
            [
              ["Cancel", null],
              ["Start watcher", "go", () => send(n)],
            ],
            !!pre,
          ); // Cancel has the keyboard when a session suggested it
        });
      };
      if (pre) showAll(b);
    });
  }
  // every line of a suggested text is on screen, none waits below the edge of its box
  function showAll(box) {
    const all = [...box.querySelectorAll("textarea")],
      heights = all.map(t => t.scrollHeight);
    all.forEach((t, i) => (t.style.height = heights[i] + 2 + "px"));
  }
  window.watcherStartForm = () => startForm();
  window.watcherSuggestForm = pre => startForm(pre);
  window.watcherPanel = () => panel();

  /* ---------- escalation: the user decides ---------- */
  // A question the watcher may not decide goes to the "Needs you" list. When Chilli can read all of it, it is the session's own
  // entry (Claude's choices, answered by the user's click) with the reason; else an entry with Approve / Deny, which lets the
  // watcher answer this one question once.
  async function askOwner(o) {
    const t = byId[o.session];
    if (!t || t.machine || !window.NeedsYou) return;
    let q = null;
    try {
      if (window.agentCheck) await agentCheck(t);
      q = window.ownerQuestion ? await ownerQuestion(t) : null;
    } catch (e) {}
    if (!byId[o.session]) return;
    if (q && q.kind === "tool" && q.hash !== o.hash) {
      J({ t: "watcherAskGone", wid: o.wid, session: o.session, key: o.key });
      return;
    } // another question by now
    if (q && q.kind === "tool" && q.hash === o.hash && q.options.length) {
      t.askNote = 'Watcher "' + o.name + '" leaves this to you: ' + needWhy(o.category) + ".";
      t.askWid = o.wid;
      t.askHash = o.hash;
      if (t.asking && window.agentChanged) agentChanged(t);
      return;
    }
    const key = "ask:" + o.wid + ":" + o.session,
      say = v => () => {
        J({ t: "watcherDecide", wid: o.wid, session: o.session, key: o.key, yes: v });
        NeedsYou.drop(key);
        ASKS.delete(key);
      },
      can = o.approve === true && !o.truncated;
    const old = ASKS.get(key);
    if (old && old.ask !== o.key) J({ t: "watcherAskGone", wid: o.wid, session: o.session, key: old.ask });
    ASKS.set(key, { wid: o.wid, t, ask: o.key, text: t.askText || "" });
    NeedsYou.put({
      key,
      session: o.session,
      title: tabTitle(t),
      where: "Watcher " + o.name,
      text: o.tool,
      note:
        (!can
          ? "Only you can answer this one. Open the session to read it."
          : "Approve lets the watcher answer Yes to this question once." +
            (o.category === "code-changed" ? " It also says: this code, as it is now, may be run again." : "")) +
        " Reason: " +
        needWhy(o.category) +
        ".",
      command: o.truncated ? "" : String(o.command || ""),
      buttons: (!can ? [] : [{ label: "Approve", main: true, yes: true, fn: say(true) }]).concat([
        { label: "Deny", fn: say(false) },
      ]),
    });
  }
  // what a run that works on its own answered No: one entry per watcher, until the user marks it as read
  let NEEDK = new Set();
  const ASKS = new Map();
  // an entry goes when its watcher no longer runs or the session shows another question
  function dropAsks() {
    const live = new Set(LIST.filter(x => x.info.state === "active").map(x => x.info.id));
    for (const [k, a] of ASKS)
      if (!live.has(a.wid) || (!a.t.asking && a.seen) || (a.text && (a.t.askText || "") !== a.text)) {
        NeedsYou.drop(k);
        ASKS.delete(k);
        J({ t: "watcherAskGone", wid: a.wid, session: a.t.id, key: a.ask });
      } else {
        a.seen = a.seen || !!a.t.asking;
        a.text = a.text || a.t.askText || "";
      }
    for (const t of tabs)
      if (t.askNote && !live.has(t.askWid)) {
        t.askNote = "";
        if (t.asking && window.agentChanged) agentChanged(t);
      }
  }
  function listNeeds() {
    if (!window.NeedsYou) return;
    dropAsks();
    const now = new Set();
    for (const x of LIST) {
      const w = x.info,
        N = (x.needs || []).filter(
          n =>
            !(
              ["not-own-worker", "only-the-owner-can-answer", "watcher-tab-asks"].includes(n.reason) &&
              byId[n.session] &&
              byId[n.session].asking
            ),
        ); // still open: the session's own entry shows it
      if (!N.length) continue;
      const key = "left:" + w.id;
      now.add(key);
      const sig = N.length + "|" + N.map(n => n.count).join() + "|" + N[N.length - 1].at;
      if (x.info && SIGS[key] === sig) continue;
      SIGS[key] = sig;
      const last = N.slice(-20);
      NeedsYou.put({
        key,
        title: "Watcher " + w.name,
        where: "Questions it could not answer",
        since: (SINCE[key] = SINCE[key] || Date.now()),
        text: N.length + (N.length > 1 ? " questions were" : " question was") + " left for you",
        note: "They were answered No, or are still open. " + (N.length > 20 ? "The newest 20:" : ""),
        command: last
          .map(
            n =>
              (byId[n.session] ? tabTitle(byId[n.session]) : "Session " + n.session) +
              ": " +
              (n.command || n.tool) +
              "\n  " +
              needWhy(n.reason) +
              (n.count > 1 ? " (asked " + n.count + " times)" : ""),
          )
          .join("\n"),
        buttons: [
          {
            label: "Watcher panel",
            main: true,
            fn: () => {
              NeedsYou.toggle();
              panel();
            },
          },
          {
            label: "Mark as read",
            fn: () => {
              J({ t: "watcherCtl", id: w.id, action: "read" });
              NeedsYou.drop(key);
              delete SIGS[key];
              delete SINCE[key];
            },
          },
        ],
      });
    }
    for (const k of NEEDK)
      if (!now.has(k)) {
        NeedsYou.drop(k);
        delete SIGS[k];
        delete SINCE[k];
      }
    NEEDK = now;
  }
  const SIGS = {},
    SINCE = {};
  /* ---------- state + usage to the window (while a watcher is active) ---------- */
  // Runs also while the window is hidden: a watcher works on its own, and this is how it knows what the sessions do.
  let lastFive = "",
    reportTimer = 0;
  function reportWhileActive() {
    if (ACTIVE === !!reportTimer) return;
    if (reportTimer) clearInterval(reportTimer);
    reportTimer = ACTIVE ? setInterval(report, 1000) : 0;
  }
  function report() {
    if (ASKS.size) dropAsks();
    for (const t of tabs) {
      if (t.machine) continue;
      const s = window.uiAgentStatusOf ? uiAgentStatusOf(t) : "unknown";
      if (s !== "unknown" && s !== t._wst) {
        t._wst = s;
        J({ t: "watcherState", id: t.id, state: s });
      }
    }
    try {
      const L = typeof LIMITS !== "undefined" ? LIMITS : null;
      const v = L && L.five && L.five.used_percentage != null ? +L.five.used_percentage : null,
        rs = v == null ? 0 : +L.five.resets_at || 0,
        key = v + "|" + rs;
      if (key !== lastFive) {
        lastFive = key;
        J(v == null ? { t: "watcherUsage" } : { t: "watcherUsage", five: v, resets: rs });
      }
    } catch (e) {}
  }

  /* ---------- "stop" typed by the user in a watcher tab ---------- */
  function hook(t) {
    if (!t || !t.term || t._wHook) return;
    t._wHook = true;
    let line = "";
    t.term.onData(d => {
      if (t._agentWriting) return;
      for (const ch of d) {
        if (ch === "\r") {
          if (/^\s*stop\s*$/i.test(line)) {
            const w = LIST.find(x => x.info.root === t.id && ["active", "paused"].includes(x.info.state));
            if (w) J({ t: "watcherCtl", id: w.info.id, action: "stop" });
          }
          line = "";
        } else if (ch === "\x7f") line = line.slice(0, -1);
        else if (ch >= " " && line.length < 40) line += ch;
      }
    });
  }
  tabs.forEach(hook);
  const nt = window.newTab;
  window.newTab = function () {
    const t = nt.apply(this, arguments);
    hook(t);
    return t;
  };

  /* ---------- prompt samples ---------- */
  function sample() {
    if (!active) return;
    if (active.machine) return toast("Not for sessions on another machine");
    if (!window.uiAgentSample) return toast("Not available");
    uiAgentSample(active).then(r => {
      if (!r || !r.text || !r.text.trim()) return toast("Nothing to save");
      J({ t: "promptSample", text: r.text, kind: r.kind });
    });
  }

  /* ---------- messages from the window, settings, palette ---------- */
  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "watcherList") {
      LIST = o.list || [];
      AUTOW = o.autoWorkers || 0;
      ACTIVE = !!o.active;
      reportWhileActive();
      drawChip();
      listNeeds();
      if ($("#wov") && $("#wov .wcard")) panel();
      return;
    }
    if (o && o.t === "watcherOpen") {
      const t = isLocalDrivePath(o.cwd) ? newTab("claude", { cwd: o.cwd }) : null;
      if (!t || !t.id) return toast("The watcher session could not be opened");
      J({ t: "watcherResumed", id: o.id, token: o.token, root: t.id });
      close();
      return;
    } // the user clicked Resume on a saved run
    if (o && o.t === "watcherAsk") {
      askOwner(o);
      return;
    }
    return route0.apply(this, arguments);
  };
  const sys0 = settingsPages.system;
  settingsPages.system = function () {
    const w = sys0 ? sys0() : el("div");
    w.append(el("h3", "", "Watcher"));
    const p = el("div", "sr"),
      tx = el("div", "stx");
    tx.append(
      el("b", "", "Start a watcher"),
      el(
        "small",
        "",
        "One Claude session steers other sessions with a brief you write (goal, done when, rules), answers their permission questions within your rules and reports back. It stops at the limits you set. To stop it, click the Watcher chip or type stop in its session.",
      ),
    );
    const b = el("button", "pill", "Start watcher…");
    b.id = "wStart";
    b.onclick = () => startForm();
    p.append(tx, b);
    w.append(p);
    return w;
  };
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    L.push({ label: "Start watcher", hint: "a Claude session that steers others", fn: startForm });
    L.push({ label: "Watcher panel", hint: LIST.length ? many(LIST.length, "watcher") : "", fn: panel });
    L.push({ label: "Save the current prompt as a test sample", hint: "for the watcher's tests", fn: sample });
    return L;
  };
  J({ t: "watcherHello" }); // saved runs show up right after the start
})();
