// The "Needs you" list, loaded on first open by needsyou.js. One entry per session that waits, stopped or finished.
// A question's buttons are the agent's own choices. The click goes to ownerAnswer (ui-agent.js), which looks at the screen
// once more and sends nothing when the question changed. Everything shown is plain text (textContent).
(function () {
  "use strict";
  const S = window.AgentStatus,
    mk = (t, c, x) => {
      const e = document.createElement(t);
      if (c) e.className = c;
      if (x != null) e.textContent = x;
      return e;
    };
  const CALM_MS = 600; // no answer is taken so soon after the list moved
  const BEAT_MS = 5000;
  const WAIT_AGAIN_MS = 400;
  let css = null;
  const TAG = {
    ask: "needs you",
    limit: "usage limit",
    error: "stopped with an error",
    lost: "not connected",
    done: "finished",
  };
  function open(anchor) {
    if (!css) {
      css = mk("link");
      css.rel = "stylesheet";
      css.href = "needsyou-panel.css";
      document.head.append(css);
    }
    const box = mk("div"),
      nodes = new Map();
    let calm = performance.now() + CALM_MS, // no answer before this moment
      gone = false,
      order = null; // keys in the order they stand on the screen
    box.id = "ny";
    box.tabIndex = -1;
    box.setAttribute("role", "dialog");
    box.setAttribute("aria-label", "Needs you");
    const hd = mk("div", "hd"),
      x = mk("button", "ib"),
      ls = mk("div", "ls"),
      ft = mk("div", "ft");
    x.innerHTML = svg("close");
    x.title = "Close (Esc)";
    x.setAttribute("aria-label", "Close");
    x.onclick = () => close();
    hd.append(mk("b", "", "Needs you"), x);
    const popups = mk("button", "pill"),
      test = mk("button", "pill", "Send a test notification");
    const drawPopups = () => {
      popups.textContent = "Desktop pop-ups: " + (toastOn() ? "on" : "off");
      popups.setAttribute("aria-pressed", String(toastOn()));
    };
    drawPopups();
    popups.title = osT("A Windows message when a session needs you or finishes while you are elsewhere");
    popups.onclick = () => {
      store.set("toast", !toastOn());
      drawPopups();
    };
    test.title = osT("Shows one Windows message now");
    test.onclick = () => {
      J({
        t: "notify",
        id: active ? active.id : 0,
        title: "Chilli",
        text: "Test notification: this is how Chilli tells you that a session needs you.",
      });
      toast(osT("Test notification sent. Nothing seen? Check Windows Settings > Notifications."), "");
    };
    ft.append(popups, test);
    box.append(hd, ls, ft);
    document.body.append(box);
    box.focus();

    const go = (e, id) => {
      const t = byId[id];
      if (!t) return;
      close();
      activate(t);
    };
    const pill = (txt, fn, main) => {
      const b = mk("button", "pill" + (main ? " go" : ""), txt);
      b.type = "button";
      b.onclick = fn;
      return b;
    };
    // the command's text; a long one: every choice except No waits until its end was on screen
    function commandBox(n, text, label) {
      const p = mk("pre", "", text);
      p.tabIndex = 0;
      p.setAttribute("aria-label", label);
      p.onscroll = () => {
        if (unread(p)) return;
        for (const b of n.wait || []) {
          b.disabled = false;
          b.title = "";
        }
      };
      n.pre = p;
      n.el.append(p);
    }
    const cleanLines = text =>
      String(text)
        .split("\n")
        .map(l => cleanText(l, 4000))
        .join("\n")
        .slice(0, 20000);
    function fill(n, e) {
      const t = byId[e.id],
        q = n.q,
        far = !!(t && t.machine); // far: a tab on another machine, only ever "Open session"
      n.el.textContent = "";
      n.pre = n.wait = null;
      const l1 = mk("div", "l1"),
        name = mk("b", "", e.outside ? cleanText(e.title, 120) : t ? tabTitle(t) : "");
      name.title = name.textContent;
      n.tm = mk("time");
      l1.append(name, mk("span", "tag " + e.type, TAG[e.type] || ""), n.tm);
      n.el.append(l1);
      const an = t && !e.outside ? agentName(t) : "",
        wh = mk(
          "div",
          "wh",
          [
            an,
            e.outside ? cleanText(e.where, 300) : far ? "on " + Machines.nameOf(t.machine.mid) : t ? short(t.cwd) : "",
          ]
            .filter(Boolean)
            .join(" · "),
        );
      wh.title = t ? t.cwd || "" : "";
      n.el.append(wh);
      const bt = mk("div", "bt"),
        see = mk("button", "pill", "Open session");
      see.type = "button";
      see.onclick = ev => go(ev, e.id);
      if (e.outside) {
        if (e.text) n.el.append(mk("div", "q", cleanText(e.text, 600)));
        if (e.note) n.el.append(mk("div", "sm", cleanText(e.note, 400)));
        if (e.command) commandBox(n, cleanLines(e.command), "Command");
        for (const x of e.buttons) {
          const b = pill(
            cleanText(x.label, 80),
            ev => {
              if (!ev.isTrusted || b.disabled || !ready()) return;
              if (x.yes && n.pre && unread(n.pre)) {
                toast("Scroll to the end of the command first.", "");
                return;
              }
              x.fn(ev);
            },
            x.main,
          );
          b._role = x.yes ? "yes" : "no";
          bt.append(b);
        }
      } else if (far) {
        n.el.append(
          mk(
            "div",
            "tx",
            cleanText(e.text || (e.type === "ask" ? t.askText : lastLine(t)), 300) ||
              (e.type === "ask" ? "It waits for an answer." : "The last task is done."),
          ),
        );
        if (e.type === "ask")
          n.el.append(mk("div", "sm", "It runs on another machine. Open the session to answer it."));
      } else if (e.type === "ask") {
        if (t && t.askNote && q && q.hash === t.askHash) n.el.append(mk("div", "sm", cleanText(t.askNote, 300)));
        if (q && q.kind === "tool") {
          n.el.append(mk("div", "q", q.question));
          if (q.tool) n.el.append(mk("div", "sm", q.tool));
          if (q.about) n.el.append(mk("div", "sm", q.about));
          if (q.command.length) commandBox(n, q.command.join("\n"), q.tool);
          if (q.wrapped)
            n.el.append(
              mk("div", "sm", "Lines are shown as they stand on the session's screen; long ones are wrapped."),
            );
          if (q.note) n.el.append(mk("div", "sm", q.note));
          if (q.sent) n.el.append(mk("div", "sm", "Answer sent."));
          else if (!q.known)
            n.el.append(
              mk("div", "sm", "Chilli cannot confirm which program asks this. Open the session to answer it."),
            );
          else if (!q.full)
            n.el.append(mk("div", "sm", "Not all of it can be shown here. Open the session to read and answer it."));
          for (const o of q.options) {
            const b = pill(o.label, ev => answer(ev, n, e, o), o.role === "yes");
            b._role = o.role;
            bt.append(b);
          }
        } else
          n.el.append(
            mk("div", "tx", cleanText((t && t.askText) || "", 300) || "It waits for an answer."),
            mk("div", "sm", "Chilli cannot answer this one safely from here. Open the session to answer it."),
          );
      } else {
        n.el.append(
          mk(
            "div",
            "tx",
            cleanText(e.text || (t && e.type === "done" ? lastLine(t) : ""), 300) || "The last task is done.",
          ),
        );
        bt.append(
          pill("Dismiss", () => {
            if (t) NeedsYou.dismiss(t);
          }),
        );
      }
      if (t) bt.append(see);
      n.el.append(bt);
      time(n, e);
      if (n.pre && unread(n.pre)) {
        n.wait = [...bt.children].filter(b => b._role && b._role !== "no");
        for (const b of n.wait) {
          b.disabled = true;
          b.title = "Scroll to the end of the command first";
        }
      }
    }
    const unread = p => p.scrollHeight - p.scrollTop - p.clientHeight > 4;
    const time = (n, e) => {
      n.tm.textContent = e.since ? S.waited(Date.now() - e.since) : "";
    };
    function ready() {
      if (performance.now() >= calm) return true;
      toast("The list just changed. Look again, then click.", "");
      return false;
    }
    async function answer(ev, n, e, o) {
      if ((byId[e.id] || {}).machine) return;
      if (!ev.isTrusted || n.busy || !ready()) return;
      if (o.role !== "no" && n.pre && unread(n.pre)) {
        toast("Scroll to the end of the command first.", "");
        return;
      }
      const t = byId[e.id],
        hash = n.q && n.q.hash;
      if (!t || !hash) return;
      n.busy = true;
      let r = "changed";
      try {
        r = await ownerAnswer(ev, t, hash, o.n);
      } catch (x) {
        r = "changed";
      }
      n.busy = false;
      if (r === "changed") {
        calm = performance.now() + CALM_MS;
        toast("The question changed, so nothing was sent. Look at it again.", "");
      }
      await look(n, e);
    }
    // reads the question again; redraws the entry only when something differs
    async function look(n, e) {
      const t = byId[e.id];
      if (!t || e.type !== "ask" || e.outside || n.reading) return;
      n.reading = true;
      let q = null;
      try {
        q = t.machine ? null : await ownerQuestion(t);
      } catch (x) {}
      n.reading = false;
      if (gone || nodes.get(e.key) !== n) return;
      if (q && q.kind === "wait") {
        setTimeout(() => {
          if (!gone && nodes.get(e.key) === n) look(n, e);
        }, WAIT_AGAIN_MS);
        if (n.q) return;
      }
      const sig = JSON.stringify(q) + "|" + (t.askText || "") + "|" + (t.askNote || "");
      if (sig === n.sig) return;
      const had = n.sig;
      n.sig = sig;
      n.q = q;
      fill(n, e);
      if (had) calm = performance.now() + CALM_MS;
    }
    function update(L) {
      if (gone) return;
      const seen = new Set();
      for (const e of L) {
        seen.add(e.key);
        let n = nodes.get(e.key);
        const s = [
          e.type,
          e.ver,
          e.text,
          e.title,
          e.where,
          e.command,
          e.id && byId[e.id] ? tabTitle(byId[e.id]) + byId[e.id].cwd : "",
        ].join("|");
        if (!n) {
          n = { el: mk("div", "en"), sig: "", s };
          nodes.set(e.key, n);
          fill(n, e);
        } else if (n.s !== s) {
          n.s = s;
          fill(n, e);
          calm = performance.now() + CALM_MS;
        }
        n.e = e;
        look(n, e);
      }
      for (const [k, n] of [...nodes])
        if (!seen.has(k)) {
          n.el.remove();
          nodes.delete(k);
        }
      const ord = L.map(e => e.key).join(",");
      if (ord !== order) {
        order = ord;
        calm = performance.now() + CALM_MS;
        const f = document.activeElement;
        const none = ls.querySelector(".no");
        if (none) none.remove();
        L.forEach((e, i) => {
          const el = nodes.get(e.key).el;
          if (ls.children[i] !== el) ls.insertBefore(el, ls.children[i] || null);
        });
        if (!L.length)
          ls.append(
            mk(
              "div",
              "no",
              "Nothing needs you right now. When a session asks a question, finishes, stops with an error or hits a usage limit, it shows up here.",
            ),
          );
        if (f && f !== document.activeElement) box.focus();
      }
    }
    // while open: waiting times, and whether a question can be answered from here (which programs run)
    const beat = () => {
      if (document.hidden) return;
      for (const n of nodes.values()) time(n, n.e);
      if ([...nodes.values()].some(n => n.e.type === "ask" && !n.e.outside))
        J({ t: "kinds", names: agentNames(), rid: 0 });
    };
    const kinds0 = window.agentKinds;
    window.agentKinds = o => {
      kinds0(o);
      for (const n of nodes.values()) look(n, n.e);
    };
    beat();
    const tick = setInterval(beat, BEAT_MS);
    const key = e => {
      if (e.key === "Escape" && !$("#pal").classList.contains("on") && !$("#cfm")) {
        e.preventDefault();
        e.stopPropagation();
        close();
      }
    };
    const out = e => {
      if (!box.contains(e.target) && !anchor.contains(e.target) && !(e.target.closest && e.target.closest("#toast")))
        close(true);
    };
    document.addEventListener("keydown", key, true);
    document.addEventListener("mousedown", out, true);
    function close(keep) {
      if (gone) return;
      gone = true;
      clearInterval(tick);
      window.agentKinds = kinds0;
      document.removeEventListener("keydown", key, true);
      document.removeEventListener("mousedown", out, true);
      box.remove();
      nodes.clear();
      NeedsYou.panelClosed();
      if (!keep && active) termFocus();
    }
    return { update, close };
  }
  window.NeedsYouPanel = { open };
})();
