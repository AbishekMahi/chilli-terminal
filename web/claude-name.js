// One name for a session and for the Claude session in it.
// Chilli to Claude: after a rename in Chilli, "/rename <name>" is typed as soon as Claude waits with an empty input, never while
// it works, asks something or holds half-written text.
// Claude to Chilli: when both had the same name and Claude's name changes, somebody used /rename there: the tab follows.
(function (root) {
  "use strict";
  const MAX = 100;
  const QUIET_MS = 1500; // no output for this long before anything is typed
  const TICK_MS = 700;
  const ASK_WHO_MS = 10000; // how often the program checks which agent runs in the session
  const ENTER_LIMIT_MS = 15000; // give up when the typed command does not show up in the input
  const nameOf = s =>
    String(s || "")
      .replace(/\s+/g, " ")
      .trim()
      .slice(0, MAX);
  const command = name => "/rename " + nameOf(name);

  // step of a waiting rename. o = what the screen shows (queue.js look), typed = the command is in the input already
  function next(o, typed, holds) {
    if (o.ended) return "drop";
    if (!o.known || !o.box) return "wait";
    if (typed) return holds ? "enter" : "wait";
    return o.st === "ready" && !o.text && !o.typing && o.quiet >= QUIET_MS ? "type" : "wait";
  }
  // the name the tab should take over from Claude, or ""
  const follow = (tab, title) =>
    tab.custom && tab.sameName && title && nameOf(title) !== nameOf(tab.name) ? nameOf(title) : "";

  if (typeof module !== "undefined" && module.exports) {
    module.exports = { nameOf, command, next, follow };
    return;
  }

  const waiting = new Map(); // session id -> {name, text: the command as typed, typedAt, askedAt}
  let timer = 0;
  root.sessionRenamed = t => {
    t.sameName = false;
    if (t.machine || t.kind !== "claude" || !t.custom || !nameOf(t.name)) {
      waiting.delete(t.id);
      return;
    }
    if (nameOf(t.title) === nameOf(t.name)) {
      t.sameName = true;
      return;
    }
    const old = waiting.get(t.id);
    waiting.set(t.id, { name: nameOf(t.name), typedAt: old ? old.typedAt : 0, text: old ? old.text : "", askedAt: 0 });
    if (!timer) timer = setInterval(tick, TICK_MS);
  };
  // marks what is typed as not the user's own typing
  const write = (t, fn) => {
    t._agentWriting = true;
    try {
      fn();
    } finally {
      t._agentWriting = false;
    }
  };
  function tick() {
    for (const [id, w] of waiting) {
      const t = byId[id],
        now = performance.now();
      if (!t || !t.custom || t.ended) {
        waiting.delete(id);
        continue;
      }
      if (!w.askedAt || now - w.askedAt > ASK_WHO_MS) {
        w.askedAt = now;
        J({ t: "queueWho", id });
        continue;
      }
      const o = SessionLook.look(t);
      if (o.agent !== "claude") continue;
      const text = w.text || command(w.name),
        act = next(o, !!w.typedAt, SessionLook.holds(o.text, text));
      if (act === "type") {
        w.typedAt = now;
        w.text = text;
        write(t, () => t.term.paste(text));
      } else if (act === "enter") {
        write(t, () => t.term.input("\r", true));
        if (text === command(w.name)) waiting.delete(id);
        else {
          // renamed again meanwhile: once more
          w.typedAt = 0;
          w.text = "";
        }
      } else if (act === "drop" || (w.typedAt && now - w.typedAt > ENTER_LIMIT_MS)) waiting.delete(id);
    }
    if (!waiting.size) {
      clearInterval(timer);
      timer = 0;
    }
  }
  // app.js calls this when Claude shows another title
  root.claudeTitle = t => {
    if (t.custom && nameOf(t.title) === nameOf(t.name)) {
      t.sameName = true;
      return;
    }
    const name = waiting.has(t.id) ? "" : follow(t, t.title);
    if (name) {
      t.name = name;
      t.sameName = true;
      J({ t: "meta", id: t.id, name });
    }
  };
})(typeof window !== "undefined" ? window : this);
