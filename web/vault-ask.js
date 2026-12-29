/* The question before a session uses a saved API key (chilli-cli keys; checks: app/VaultAgent.cs). Loaded by ui-agent.js on
   first use. Only a real click of the user allows something; every text is shown with textContent. */
(function () {
  "use strict";
  const CLICK_GUARD_MS = 700;
  const KEY_GUARD_MS = 1500; // Tab, Tab, Enter meant for a shell: a button takes a key only after a pause
  const el = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x !== undefined) e.textContent = x;
    return e;
  };
  const fail = (error, message) => ({ ok: false, error, message });
  const css = el("style");
  css.textContent = `#cfm .cfb.vq{width:min(600px,92vw);max-height:88vh;overflow:auto;outline:0}
.vq small{display:block;color:var(--muted);margin-bottom:3px}.vq .cfpre{max-height:34vh;overflow:auto;margin-bottom:10px;white-space:pre-wrap;overflow-wrap:anywhere}
.vq .cfr{flex-wrap:wrap}`;
  document.head.appendChild(css);
  let open = null; // {id, end(), say(text)}

  function show(a, ctx) {
    if (a.deadline && Date.now() > a.deadline) return fail("window_busy", "the request arrived too late");
    const pairing = [...document.querySelectorAll(".pairbox")].some(x => x.getClientRects().length);
    if (ctx.busy() || pairing || inDialog() || $("#wov")) return fail("window_busy", "a dialog is open");
    if (ctx.typing()) return fail("window_busy", "the user is typing: try again in a moment");
    if (typeof a.id !== "string" || !Array.isArray(a.names)) return fail("bad_request", "not a question");
    if (a.use === "setup") {
      if (window.VaultSetup) return VaultSetup.show(a, ctx);
      // asked again after loading: something may have opened meanwhile
      return loadScript("vault-setup.js").then(() => show(a, ctx));
    }
    const q = VaultCore.question(a),
      back = el("div", "cfm"),
      box = el("div", "cfb vq"),
      row = el("div", "cfr"),
      title = el("h4", "", q.title),
      note = el("p", "", "");
    back.id = "cfm";
    title.id = "vqTitle";
    box.tabIndex = -1;
    box.setAttribute("role", "dialog");
    box.setAttribute("aria-modal", "true");
    box.setAttribute("aria-labelledby", "vqTitle");
    note.setAttribute("role", "alert");
    // the session chooses its own title: quoted and short, so it does not read as part of this sentence
    const t = byId[a.by],
      who = t ? ', named "' + VaultCore.plain(String(tabTitle(t)).slice(0, 40)) + '",' : "";
    box.append(title, el("p", "", "Session " + a.by + who + " asks. " + q.about));
    const texts = [];
    for (const [label, value] of q.rows)
      if (value) {
        const pre = el("div", "cfpre", value);
        texts.push(pre);
        box.append(el("small", "", label), pre);
      }
    if (a.use !== "run" && VaultCore.openAddress(a.address))
      box.append(el("p", "", "This address starts with http://, so others in the network can read the key."));
    if (a.always) box.append(el("p", "", q.alwaysNote));
    if (a.everything && q.everything) box.append(el("p", "", q.everythingNote));

    let from = performance.now(),
      tabAt = from,
      sent = false;
    // the click that brings the window to the front is no answer
    const awake = () => (from = performance.now());
    const wait = setTimeout(() => end(), Math.min(600, Math.max(1, +a.seconds || 100)) * 1000);
    const end = () => {
      clearTimeout(wait);
      document.removeEventListener("keydown", onKey, true);
      removeEventListener("focus", awake);
      back.remove();
      if (open && open.id === a.id) open = null;
      termFocus();
    };
    const send = decision => {
      if (sent) return;
      sent = true;
      J({ t: "vault", op: "answer", id: a.id, decision });
    };
    const button = (text, cls, decision) => {
      const b = el("button", cls, text);
      b.onclick = e => {
        // a click meant for something else must not land here
        if (!e.isTrusted || performance.now() - from < CLICK_GUARD_MS) return;
        if (e.detail === 0 && performance.now() - tabAt < KEY_GUARD_MS) return; // pressed with a key
        send(decision);
      };
      return b;
    };
    // a long text can hide its end: nothing is allowed before the user has seen all of it
    const unread = new Set(),
      more = el("p", "vqmore", "This is longer than the box. Scroll to its end before you allow it.");
    const seen = pre => {
      if (pre.scrollTop + pre.clientHeight < pre.scrollHeight - 4) return;
      unread.delete(pre);
      locked();
    };
    const locked = () => {
      more.hidden = !unread.size;
      for (const b of buttons) if (b !== no) b.disabled = !!unread.size;
    };
    const no = el("button", "pill", "Don't allow");
    no.onclick = () => send("no");
    const buttons = [no];
    if (a.always) buttons.push(button(q.always, "pill", "always"));
    if (a.everything && q.everything) buttons.push(button(q.everything, "pill", "everything"));
    buttons.push(button(q.once, "pill go", "once"));
    // no button has the keyboard: Enter or Space typed for a session cannot accept
    const onKey = e => {
      if (!back.isConnected) return end(); // another question took its place
      if (e.key === "Escape") {
        e.preventDefault();
        e.stopPropagation();
        send("no");
      } else if (e.key === "Tab") {
        e.preventDefault();
        tabAt = performance.now();
        if (performance.now() - from < CLICK_GUARD_MS) return;
        const stops = [...texts.filter(x => x.tabIndex === 0), ...buttons.filter(b => !b.disabled)],
          i = stops.indexOf(document.activeElement),
          n = stops.length;
        stops[e.shiftKey ? (i <= 0 ? n - 1 : i - 1) : (i + 1) % n].focus();
      } else if (
        !["Enter", " ", "Shift", "ArrowUp", "ArrowDown", "PageUp", "PageDown", "Home", "End"].includes(e.key)
      ) {
        // somebody is typing for a session
        from = performance.now();
        box.focus({ preventScroll: true });
      }
    };
    row.append(...buttons);
    box.append(more, note, row);
    back.append(box);
    document.body.appendChild(back);
    for (const pre of texts)
      if (pre.scrollHeight > pre.clientHeight + 4) {
        unread.add(pre);
        pre.tabIndex = 0;
        pre.onscroll = () => seen(pre);
      }
    locked();
    document.addEventListener("keydown", onKey, true);
    addEventListener("focus", awake);
    setTimeout(() => box.focus({ preventScroll: true }), 0);
    open = {
      id: a.id,
      end,
      // the click did not count: the question stays, with the reason
      say: text => {
        sent = false;
        from = performance.now();
        note.textContent = text;
      },
    };
    if (t && !document.hasFocus() && window.notify) notify("ask", t, "wants to use a saved API key");
    return { ok: true, data: { shown: true } };
  }

  function answered(o) {
    if (!open || open.id !== o.id) return;
    const why = VaultCore.plain(String(o.why || "")).slice(0, 200);
    if (/^(Click|This is not possible)/.test(why)) return open.say(why);
    open.end();
    if (why) toast(why, "err");
  }
  window.VaultAsk = { show, answered };
})();
