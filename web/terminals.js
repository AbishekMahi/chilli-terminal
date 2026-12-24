// Activity > Terminals: the commands Claude runs in this session as a list, and the output of the selected one in a real
// terminal, live while it runs (app/ActivityHost.cs ReadLive). Read only: nothing here types or runs anything. All text is
// untrusted: secrets are masked, and only colour and line control sequences reach the terminal.
(function () {
  "use strict";
  const mk = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x != null) e.textContent = x;
    return e;
  };
  const M = window.ActivityModel,
    KEEP = 40, // finished commands in the list
    TEXT_CAP = 400000, // characters of live output kept for copying
    KNOWN_CAP = 500,
    FEED_MS = 500,
    REPLY_LIMIT_MS = 4000; // ask again when no answer came by then
  let root = null,
    api = null,
    term = null,
    fit = null,
    ro = null,
    now = null,
    sig = "",
    pin = new Map(); // pin: session id -> the command the user chose
  const running = e => e.state === "run" || e.state === "bg";
  const cmds = s => s.model.entries.filter(e => e.kind === "cmd" && !e.orphan);
  const title = e => api.shown(cleanText(e.desc || (e.cmd || e.sum || "").split("\n")[0], 200)) || "Command";
  // colours, erase and cursor-in-line stay; everything that could reach outside the terminal goes (titles, links, clipboard, modes)
  const safe = s =>
    s
      .replace(/[\x00-\x06\x0b\x0c\x0e-\x1a\x1c-\x1f\x7f-\x9f]/g, "") // the bell stays: it ends a title sequence, removed next
      .replace(/\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)?|\x1b[PX^_][^\x1b]*(?:\x1b\\)?|\x07/g, "")
      .replace(/\x1b\[([0-?]*)[ -\/]*([@-~])/g, (m, a, k) => (/^[\d;:]*$/.test(a) && "mKGACDJ".includes(k) ? m : ""))
      .replace(/\x1b(?!\[[\d;:]*[mKGACDJ])[()]?/g, "");
  // Secrets, line by line and across pieces. A colour code next to a token must not hide it from the patterns, so they look at the
  // line without colours; a line with a secret loses its colours. st: key = inside a private key, pre = the unfinished line shown so far.
  function mask(text, st, show) {
    let out = "";
    for (const part of text.split(/(\r?\n|\r)/)) {
      if (/^\r?\n$|^\r$/.test(part)) {
        if (!st.key) {
          out += part;
          st.pre = "";
        }
        continue;
      }
      if (!part) continue;
      const plain = part.replace(/\x1b\[[\d;:]*[A-Za-z]/g, "");
      if (st.key) {
        if (/-----END [A-Z ]*PRIVATE KEY-----/.test(plain)) st.key = false;
        continue;
      }
      const all = st.pre + plain,
        m = show(all);
      if (m !== all) {
        if (/-----BEGIN [A-Z ]*PRIVATE KEY-----/.test(all) && !/-----END /.test(all)) st.key = true;
        out += (st.pre ? "\r\x1b[K" : "") + m + (st.key ? "\n" : "");
      } else out += part;
      st.pre = all;
    }
    return out;
  }
  // may an unfinished line be shown already? Dots and bars yes; anything that could be the first half of a secret waits for its end
  const early = s => !/[A-Za-z0-9_+\/=-]{8}|[:=]\s*\S*$|key|token|secret|pass|auth|bearer|basic/i.test(s);
  function pick(s, id) {
    const L = cmds(s),
      p = pin.get(id);
    let e = p && L.find(x => x.id === p);
    if (e) return e;
    for (let i = L.length - 1; i >= 0; i--) if (running(L[i])) return L[i];
    return L[L.length - 1] || null;
  }

  function mount(b, a) {
    api = a;
    sig = "";
    now = null;
    root = mk("div", "aterm");
    root.id = "aterm";
    const top = mk("div", "atop");
    top.append(a.switcher(), mk("span", "atn"));
    root.append(top, mk("div", "atb"));
    b.append(root);
  }
  function leave() {
    stop();
    root = null;
    for (const id of [...pin.keys()]) if (!byId[id]) pin.delete(id);
  }
  function screen(box) {
    term = new Terminal({
      ...termOptions(),
      disableStdin: true,
      cursorBlink: false,
      cursorInactiveStyle: "none",
      convertEol: true,
      scrollback: 5000,
      fontSize: Math.max(10, (CFG.font.size || 14) - 2),
    });
    fit = new FitAddon.FitAddon();
    term.loadAddon(fit);
    term.open(box);
    term.attachCustomKeyEventHandler(e => {
      if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === "c" && term.hasSelection()) {
        if (e.type === "keydown") navigator.clipboard.writeText(term.getSelection());
      }
      return false;
    });
    const refit = () => {
      try {
        fit.fit();
      } catch (e) {} // no size while the panel is hidden
    };
    refit();
    ro = new ResizeObserver(refit);
    ro.observe(box);
  }

  function render() {
    if (!root) return;
    const t = active,
      b = root.querySelector(".atb"),
      n = root.querySelector(".atn"),
      s = t ? api.state(t.id) : null,
      L = s ? cmds(s) : [],
      R = L.filter(running);
    n.textContent = R.length ? R.length + " running" : L.length ? "Nothing running" : "";
    if (!L.length) {
      sig = "";
      stop();
      b.textContent = "";
      const z = mk("div", "atz"),
        claude = t && t.kind === "claude";
      z.append(
        mk(
          "b",
          "",
          claude ? (s && !s.loaded ? "Reading this session…" : "No commands yet") : "This session is a plain shell",
        ),
        mk(
          "span",
          "",
          claude
            ? "Builds, tests and other commands Claude runs here show up with their live output."
            : "Its own terminal shows everything it runs. For a Claude session, its builds and tests show up here.",
        ),
      );
      b.append(z);
      return;
    }
    const e = pick(s, t.id),
      done = L.filter(x => !running(x))
        .slice(-KEEP)
        .reverse(),
      list = R.slice().reverse();
    const g = [t.id, e.id, list.map(x => x.id + x.state), done.map(x => x.id + x.state)].join();
    if (g !== sig) {
      sig = g;
      let l = b.querySelector(".atl"),
        top = l ? l.scrollTop : 0;
      if (!l) {
        b.textContent = "";
        l = mk("div", "atl");
        b.append(l, mk("div", "ato"));
      }
      l.textContent = "";
      l.setAttribute("role", "listbox");
      l.setAttribute("aria-label", "Commands of this session");
      const row = x => {
        const r = mk("button", "ati" + (x === e ? " on" : "") + (running(x) ? "" : " old"));
        r.type = "button";
        r.setAttribute("role", "option");
        r.setAttribute("aria-selected", String(x === e));
        r.title = api.shown(x.cmd || "").slice(0, 1000);
        const d = mk("span", "ats " + (running(x) ? "run" : x.state)),
          tm = mk("time", "", dur(x));
        if (running(x)) tm.dataset.run = x.start;
        d.title = word(x);
        r.append(d, mk("b", "", title(x)), tm);
        r.onclick = () => {
          pin.set(t.id, x.id);
          render();
        };
        l.append(r);
      };
      if (list.length) {
        l.append(mk("div", "ath", "Running"));
        list.forEach(row);
      }
      if (done.length) {
        l.append(mk("div", "ath", "Finished"));
        done.forEach(row);
      }
      l.scrollTop = top;
      if (!now || now.e.id !== e.id || now.tid !== t.id) open(e, t);
      else foot();
    }
    feed();
  }
  const dur = x =>
    running(x) ? (x.start ? M.fmtDur(Date.now() - x.start) : "") : x.start && x.end ? M.fmtDur(x.end - x.start) : "";
  function word(x) {
    if (x.state === "bg") return "Running in the background";
    if (x.state === "run") return "Running";
    if (x.state === "ok") return "Finished";
    if (x.state === "stop") return "Stopped";
    return "Failed" + (x.exit ? " (exit code " + x.exit + ")" : "");
  }
  function stop() {
    if (ro) {
      ro.disconnect();
      ro = null;
    }
    if (term) {
      term.dispose();
      term = null;
      fit = null;
    }
    now = null;
  }
  function open(e, t) {
    stop();
    const o = root.querySelector(".ato");
    o.textContent = "";
    const c = mk("div", "atc"),
      code = mk("code", "", api.shown(e.cmd || e.sum));
    code.title = "Click to show the whole command";
    code.onclick = () => {
      if (!getSelection().toString()) c.classList.toggle("full");
    };
    const ib = (i, l, fn) => {
      const x = mk("button", "ib");
      x.type = "button";
      x.innerHTML = svg(i);
      x.title = l;
      x.setAttribute("aria-label", l);
      x.onclick = fn;
      return x;
    };
    c.append(
      code,
      ib("copy", "Copy the output", () => {
        if (now) Activity.copy(M.cleanOut(now.text || e.out), "Output");
      }),
      ib("term", "Copy the command and open a shell there (nothing is run)", () => Activity.runAgain(e)),
    );
    const x = mk("div", "atx");
    o.append(c, x, mk("div", "atf"));
    now = { e, tid: t.id, text: "", at: 0, path: "", out: null, busy: 0, tries: 0, shut: false };
    screen(x);
    foot();
  }
  function foot() {
    if (!now) return;
    const f = root.querySelector(".atf"),
      e = now.e;
    f.textContent = "";
    const s = mk("span", "s " + (running(e) ? "" : e.state), word(e)),
      d = mk("span", "", dur(e));
    if (running(e)) d.dataset.run = e.start;
    f.append(s, d, mk("span", "p", e.cwd ? api.short(e.cwd) : ""));
    if (e.note) f.append(mk("span", "", api.shown(e.note)));
    if (
      pin.get(now.tid) === e.id &&
      api.state(now.tid).model.entries.some(x => x.kind === "cmd" && running(x) && x !== e)
    ) {
      const x = mk("button", "actbtn", "Show what is running");
      x.onclick = () => {
        pin.delete(now.tid);
        sig = "";
        render();
      };
      f.append(x);
    }
  }
  // what is on the screen: the live file while there is one, else the result in Claude's record
  function write(text, fresh) {
    const b = term.buffer.active,
      end = b.viewportY >= b.baseY;
    if (fresh) {
      term.reset();
      now.st = { key: false, pre: "" };
    }
    term.write(mask(safe(text), now.st, api.shown), () => {
      if (term && (end || fresh)) term.scrollToBottom();
    });
  }
  function feed() {
    if (!now || !term) return;
    const e = now.e,
      s = api.state(now.tid);
    if (!running(e) && !e.bg) {
      if (now.out !== e.out && !(now.text && now.text.length >= e.out.length)) {
        now.out = e.out;
        now.text = "";
        write(e.out || "\x1b[2m(no output)\x1b[0m", true);
      }
      if (!now.shut) {
        now.shut = true;
        foot();
      }
      return;
    }
    if (now.shut) return;
    if (now.busy && performance.now() - now.busy < REPLY_LIMIT_MS) return;
    if (!s.file) return;
    now.busy = performance.now();
    const wait = s.model.entries.filter(x => x.kind === "cmd" && x.state === "run" && !x._live),
      known = s.model.entries
        .map(x => (x.bg ? x.bg.path : x._live))
        .filter(Boolean)
        .slice(-KNOWN_CAP);
    J({
      t: "activity",
      live: e.id,
      id: now.tid,
      cwd: active.cwd || "",
      file: s.file,
      start: e.start,
      nth: Math.max(0, wait.indexOf(e)),
      path: (e.bg && e.bg.path) || e._live || "",
      from: now.at,
      skip: known,
    });
  }
  function onHost(o, s) {
    const e = s.model.byId.get(o.key);
    if (!e || !now || now.e !== e || now.tid !== o.id || !term) return;
    now.busy = 0;
    if (!o.ok) {
      if (++now.tries > 3 && !now.text && !now.said) {
        now.said = true;
        write(
          "\x1b[2m" +
            (running(e) ? "No output yet" : e.bg ? "The output of this command is not kept any more" : "(no output)") +
            "\x1b[0m",
          true,
        );
      }
      if (!running(e)) now.shut = true;
      return;
    }
    now.tries = 0;
    e._live = o.path;
    const next = +o.next || 0,
      at = +o.at || 0;
    let text = String(o.text || "");
    if (at !== now.at && now.at) now.text = ""; // more than fits at once, or a new file: start from what came
    // a line that is not finished waits for its end (or one quiet look), so a secret is never shown in two halves
    if (text) {
      text = (now.half || "") + text;
      const i = Math.max(text.lastIndexOf("\n"), text.lastIndexOf("\r")) + 1;
      now.half = text.slice(i);
      text = text.slice(0, i);
    } else if (now.half && (!running(e) || early(now.half))) {
      text = now.half;
      now.half = "";
    }
    if (text) {
      const fresh = !now.text;
      now.said = false;
      now.text = (now.text + text).slice(-TEXT_CAP);
      write(text, fresh);
    }
    now.at = next;
    if (!running(e) && !text && !now.half) {
      now.shut = true;
      foot();
    }
  }
  let last = 0;
  function tick() {
    if (!root) return;
    for (const x of root.querySelectorAll("[data-run]"))
      if (+x.dataset.run) x.textContent = M.fmtDur(Date.now() - x.dataset.run);
    const n = performance.now();
    if (n - last >= FEED_MS && !document.hidden) {
      last = n;
      feed();
    }
  }
  window.Terminals = { mount, leave, render, onHost, tick, safe, mask, _now: () => now, _term: () => term };
})();
