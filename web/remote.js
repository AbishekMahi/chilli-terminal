/* Phone access, the part that is always loaded: answers the server's questions (app/RemoteServer.cs) about sessions, screens and
   chats, sends what a phone answers, and shows a sign with Stop while it is on. Settings > Phone is in remote-page.js. */
(function () {
  "use strict";
  const { el, routes, palette } = window.PageExtras;
  let ST = { on: false, devices: [], connected: [] }; // what the program said last
  let epoch = 0; // goes up when a right is taken away: answers already on their way then stop

  // a click that takes something away counts at once, before the program has handled it
  const TAKES_AWAY = ["stop", "revoke", "disconnect", "lockAll"]; // "shells" off takes effect in the program, not here
  const send = (op, fields) => {
    if (TAKES_AWAY.includes(op) || (op === "allow" && !fields.on)) epoch++;
    J(Object.assign({ t: "remote", op }, fields || {}));
  };

  /* ---------------- the sign in the status bar ---------------- */
  const statusButton = (cls, text, title, onClick) => {
    const b = el("button", cls, text);
    b.type = "button";
    b.title = title;
    b.onclick = onClick;
    return b;
  };
  const span = el("span");
  const chip = statusButton("chip on", "Phone access on", "", () => openSettings("remote"));
  span.id = "phoneOn";
  span.setAttribute("role", "status");
  span.append(
    chip,
    statusButton("chip", "Stop", "Switch phone access off now", () => send("stop")),
  );
  const plus = document.querySelector("#sPlus");
  if (plus) plus.after(span);
  else document.body.append(span);

  const leftText = s =>
    s >= 3600
      ? Math.floor(s / 3600) + " h " + Math.floor((s % 3600) / 60) + " min"
      : Math.max(1, Math.ceil(s / 60)) + " min";
  function sign() {
    span.classList.toggle("on", !!ST.on);
    if (!ST.on) return;
    const phones = (ST.connected || []).length;
    const outside = ST.mode !== "local";
    chip.textContent =
      (outside ? "Phone access on" : osT("Phone page on (this PC only)")) + (phones ? " (" + phones + ")" : "");
    chip.title =
      (outside ? osT("Paired phones can reach the sessions of this PC. ") : "") +
      (phones ? phones + (phones > 1 ? " phones" : " phone") + " connected. " : "") +
      (ST.answering ? "A connected phone may answer. " : "") +
      (ST.shells ? "Phones may type commands in shells. " : "") +
      "Switches off in " +
      leftText(ST.left) +
      ".";
  }

  /* ---------------- questions from the server ---------------- */
  // Text goes out masked, with the same masks as "read" for agents. If they cannot be loaded, nothing goes out.
  let masks = null;
  const dlg = () =>
    window.UiAgentDialog
      ? Promise.resolve(window.UiAgentDialog)
      : masks ||
        (masks = (window.ActivityModel ? Promise.resolve() : loadScript("activity-model.js"))
          .then(() => loadScript("uiagent-dialog.js"))
          .then(() => window.UiAgentDialog)
          .catch(e => {
            masks = null;
            throw e;
          }));
  const SHOW = 100; // lines a phone gets
  const ABOVE = 40; // read as well, so that a key that starts above them is masked too
  const MAX_JOINED = 8000; // characters of one line that the terminal wrapped

  // the last count lines that hold text, wrapped ones joined again
  function lines(t, count) {
    const buffer = t.term.buffer.active;
    const out = [];
    let end = buffer.baseY + t.term.rows - 1;
    while (end > 0) {
      const line = buffer.getLine(end);
      if (line && line.translateToString(true).trim()) break;
      end--;
    }
    let text = "";
    for (let i = end; i >= 0 && out.length < count; i--) {
      const line = buffer.getLine(i);
      if (!line) continue;
      text = line.translateToString(true) + text;
      if (!line.isWrapped || text.length > MAX_JOINED) {
        out.push(text);
        text = "";
      }
    }
    return out.reverse();
  }
  const phoneTitle = (D, t) => cleanText(D.redact(cleanText(tabTitle(t), 300)), 120);
  // which agent runs in a session ("" = none) and, for a local model, its name: masked, and never a path
  const agentOf = t => (typeof agentRuns === "function" ? agentRuns(t) : "") || "";
  const modelOf = (D, t) => {
    if (!t.local) return "";
    const name = String(t.local.model || "")
      .split(/[\\/]/)
      .pop();
    return name === "chilli-local" ? "built in" : cleanText(D.redact(cleanText(name, 200)), 60) || "local model";
  };
  const waited = t => (t.asking && t.askSince ? Math.max(0, Math.round((Date.now() - t.askSince) / 1000)) : 0);
  const mayAnswer = s => (s.devices || []).filter(d => d.can).map(d => d.id);

  /* ---------------- the chat: the agent's own record of a session (app/PhoneChat.cs reads it), masked here ---------------- */
  const RECORD_MS = 4000;
  const chats = new Map(); // session id -> the version the phones have
  const waits = new Map(); // question number -> who waits for the record
  let asks = 0;
  const record = (t, stamp, more) =>
    new Promise(resolve => {
      const q = ++asks;
      waits.set(q, resolve);
      setTimeout(() => {
        if (waits.delete(q)) resolve(null);
      }, RECORD_MS);
      send("chatRead", { id: t.id, q, cwd: t.cwd || "", ttl: t.title || "", stamp, ...more });
    });
  // The masking hides a line over 2000 characters, and a long paragraph is one line. It is parted between two words,
  // and only where nothing around that place looks like a secret: a secret in two halves would not be recognised. Without
  // such a place the line stays hidden
  const PART = 1900,
    AROUND = 600,
    STEP = 40,
    JOIN = "\uE000";
  function parted(D, line) {
    if (line.length <= PART) return line;
    const parts = [];
    let from = 0;
    while (line.length - from > PART) {
      let at = -1;
      for (let p = line.lastIndexOf(" ", from + PART); p > from + STEP; p = line.lastIndexOf(" ", p - STEP)) {
        const near = line.slice(Math.max(0, p - AROUND), p + AROUND);
        if (D.redact(near) !== near) continue;
        at = p + 1;
        break;
      }
      if (at < 0) return line;
      parts.push(line.slice(from, at - 1));
      from = at;
    }
    parts.push(line.slice(from));
    return parts.join(JOIN + "\n");
  }
  const plain = (D, s) => {
    const whole = String(s == null ? "" : s)
      .replaceAll(JOIN, "")
      .replace(/\t/g, "  ")
      .split("\n")
      .map(l => parted(D, l))
      .join("\n");
    const lines = D.redact(whole).split("\n");
    return lines
      .map((l, i) => {
        const goesOn = l.endsWith(JOIN);
        return cleanText(goesOn ? l.slice(0, -1) : l, 4000) + (i === lines.length - 1 ? "" : goesOn ? " " : "\n");
      })
      .join("");
  };
  // only after masking: half a key would not be recognised
  const cutTo = (s, n, end) => (s.length <= n ? s : s.slice(0, n) + end);
  const PICTURE = /^[rf][0-9a-f-]{1,60}$/;
  const MAX_FULL = 100000;
  function chatItem(D, i) {
    const kind = ["me", "ai", "step"].includes(i.k) || (i.k === "pic" && PICTURE.test(i.p || "")) ? i.k : "note";
    const oneLine = i.k === "step" || i.k === "pic";
    const x = plain(D, i.x); // masked whole, cut after
    return {
      a: Number.isSafeInteger(i.a) ? i.a : undefined,
      i: Number.isSafeInteger(i.i) ? i.i : undefined,
      w: i.w === true ? true : undefined,
      more: !oneLine && x.length > 6000 ? true : undefined,
      k: kind,
      p: i.k === "pic" ? String(i.p) : undefined,
      n: cutTo(plain(D, i.n), 60, "…"),
      x: oneLine ? cutTo(x, 160, "…") : cutTo(x, 6000, "\n\n(The rest is on your computer.)"),
    };
  }
  // an older block, or one item's whole text, of the conversation the phone names. Masked like the newest block
  async function older(D, t, o) {
    const read = await record(t, "", {
      sid: String(o.hash || ""),
      at: String(o.text),
      n: o.what === "full" ? o.n : -1,
    });
    if (!read) return null;
    if (read.changed || !Array.isArray(read.items)) return { id: t.id, changed: true };
    if (o.what === "older")
      return { id: t.id, sid: read.sid, from: read.from, items: read.items.map(i => chatItem(D, i)) };
    const one = read.items[0];
    return { id: t.id, sid: read.sid, x: cutTo(plain(D, one.x), MAX_FULL, "\n\n(The rest is on your computer.)") };
  }
  async function chat(D, t, have) {
    for (const id of [...chats.keys()]) if (!tabs.some(x => x.id === id)) chats.delete(id);
    const old = chats.get(t.id);
    const same = { id: t.id, same: true };
    const read = await record(t, old ? old.stamp : "");
    if (!read) return old && have === old.ver ? same : null;
    let now = old;
    if (!read.same || !old) {
      if (!Array.isArray(read.items)) {
        chats.delete(t.id);
        return null;
      }
      const items = read.items.map(i => chatItem(D, i));
      now = {
        stamp: read.stamp,
        sid: read.sid || "",
        from: read.from || 0,
        items,
        ver: D.hash(JSON.stringify([read.sid, items])),
      };
      chats.set(t.id, now);
    }
    return have === now.ver ? same : { id: t.id, ver: now.ver, sid: now.sid, from: now.from, items: now.items };
  }

  const stateOf = t => (t.asking ? "needs you" : t.busy ? "working" : t.done ? "finished" : "");
  async function answer(o) {
    let data = null;
    const asked = epoch;
    const inTime = () => epoch === asked && ST.on && Date.now() < o.until;
    // sessions on other machines are never shown
    const get = id => {
      const t = Object.prototype.hasOwnProperty.call(byId, id) ? byId[id] : null;
      return t && tabs.includes(t) && !t.ended && !t.machine && t.term ? t : null;
    };
    try {
      const D = await dlg();
      if (o.what === "list")
        data = tabs
          .filter(t => !t.ended && !t.machine)
          .map(t => ({
            id: t.id,
            title: phoneTitle(D, t),
            cwd: D.redact(cleanText(short(t.cwd || ""), 300)),
            state: stateOf(t),
            agent: agentOf(t),
            model: modelOf(D, t),
            waited: waited(t),
            ask: t.asking ? D.redact(cleanText(t.askText || "", 300)) : "",
          }));
      else if (o.what === "screen") {
        const t = get(o.id);
        if (t) {
          let q = { kind: "none" };
          try {
            q = await phoneQuestion(t);
          } catch (e) {} // a question that cannot be read is not offered
          data = {
            id: t.id,
            title: phoneTitle(D, t),
            state: stateOf(t),
            agent: agentOf(t),
            model: modelOf(D, t),
            q,
          };
          if (!o.lite)
            data.lines = D.readText(lines(t, SHOW + ABOVE), 1 << 20)
              .lines.slice(-SHOW)
              .map(x => cleanText(x, 400));
        }
      } else if (o.what === "draft") {
        // is something typed on the computer and not sent? A tab the phone must not reach gets no answer at all
        const t = get(o.id);
        data = t ? !!(t._ownerDirty || t._lineUnknown) : null;
      } else if (o.what === "chat") {
        const t = get(o.id);
        if (t) {
          data = await chat(D, t, typeof o.have === "string" ? o.have : "");
          if (!get(o.id)) data = null;
        }
      } else if (o.what === "older" || o.what === "full") {
        const t = get(o.id);
        if (t) {
          data = await older(D, t, o);
          if (!get(o.id)) data = null;
        }
      } else if (o.what === "halt") {
        const t = get(o.id);
        data = t ? await phoneHalt(t, inTime) : "changed";
      } else if (o.what === "answer") {
        const t = get(o.id);
        data = !t
          ? "changed"
          : o.text != null
            ? await phoneReply(t, o.hash, o.text, inTime, Array.isArray(o.files) ? o.files.map(String) : [])
            : await phoneAnswer(t, o.hash, o.n, inTime);
        if (data === "changed" && Date.now() >= o.until) data = "late";
      }
    } catch (e) {
      data = null; // the phone is told that there is nothing
    }
    J({ t: "remote", op: "reply", rid: o.rid, data });
  }

  /* ---------------- Settings > Phone: its page loads when it is opened the first time ---------------- */
  const POLL_MS = 2000;
  let page = null; // window.PhonePage once loaded
  let pageBox = null;
  let poll = 0;
  let loading = null;
  window.PhoneAccess = {
    get state() {
      return ST;
    },
    send,
    leftText,
  };
  function loadPage() {
    if (!loading) {
      const css = document.createElement("link");
      css.rel = "stylesheet";
      css.href = "remote.css";
      document.head.append(css);
      loading = loadScript("remote-page.js")
        .then(() => (page = window.PhonePage))
        .catch(e => {
          loading = null;
          css.remove();
          toast("The phone page could not load. Restart Chilli.", "err");
          throw e;
        });
    }
    return loading;
  }

  function onState(o) {
    // however a phone lost its right to answer, not only by a click here
    if (!o.on || mayAnswer(ST).some(id => !mayAnswer(o).includes(id))) epoch++;
    const before = ST;
    ST = o;
    sign();
    if (page) page.changed(before);
  }
  routes.remote = o => {
    if (o.op === "ask") return answer(o);
    if (o.op === "chatItems") {
      const done = waits.get(o.q);
      waits.delete(o.q);
      if (done) done(o);
    } else if (o.op === "shellCleared") {
      const t = tabs.find(x => x.id === o.id);
      if (t) t._ownerDirty = t._lineUnknown = false;
    } else if (o.op === "passSet") {
      if (page) page.passwordSaved(o);
    } else if (o.op === "paired") {
      if (page) page.paired();
      send("state");
      toast("Phone paired: " + cleanText(o.name, 40) + ". It can look, not answer.", "ok");
    } else if (o.op === "state") onState(o);
  };

  // "Open on phone…" in the menu of a session
  window.phoneOpen = t => {
    if (!t || t.machine || t.ended) return;
    loadPage().then(
      p => {
        p.openSession(t);
        openSettings("remote");
      },
      () => {}, // loadPage told the user
    );
  };

  if (window.settingsSections && !settingsSections.some(s => s[0] === "remote")) {
    settingsSections.splice(
      Math.max(
        0,
        settingsSections.findIndex(s => s[0] === "keys"),
      ),
      0,
      ["remote", "Phone"],
    );
    settingsPages.remote = () => {
      const box = (pageBox = el("div", "phonepage"));
      loadPage().then(
        p => {
          if (pageBox !== box) return;
          p.open(box);
          send("state");
        },
        () => {}, // loadPage told the user
      );
      clearInterval(poll);
      // the time left and the seconds of the code; stops when the page is closed
      poll = setInterval(() => {
        if (!box.isConnected) clearInterval(poll);
        else if (ST.on) send("state");
      }, POLL_MS);
      return box;
    };
  }

  palette.push(
    { label: "Phone access…", hint: "see and answer sessions from your phone", fn: () => openSettings("remote") },
    {
      label: "Phone access: stop now",
      hint: "",
      fn: () => {
        send("stop");
        toast("Phone access stopped");
      },
    },
  );
  send("state");
})();
