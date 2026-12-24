// The question before git runs in a folder (Changes panel) and the list of allowed folders (Settings > Git folders).
// Program side: app/GitTrustHost.cs. The button only works for a real click or key press; nothing asks by itself.
(() => {
  "use strict";
  const CLICK_GUARD_MS = 500;
  const FORM_FOLDERS = 10;
  const el = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x !== undefined) e.textContent = x;
    return e;
  };
  let since = 0,
    shownFor = "";
  window.gitTrustAsk = (box, ask, why) => {
    if (!why && shownFor !== ask.top) {
      shownFor = ask.top;
      since = performance.now();
    }
    // why = drawn in a list (watcher form): the buttons move when one goes away, so each drawing waits again
    const from = why ? performance.now() : since;
    const w = el("div", "gta"),
      b = el("button", why ? "pill" : "pill go", why ? "Allow git in this folder" : "Show changes for this folder");
    w.append(
      el("b", "", why || "Show changes in this folder?"),
      el("div", "gtp", cleanText(ask.top, 300)),
      el("p", "", "Git can start programs that the folder's own settings name. Do this only for folders you trust."),
      b,
    );
    w.querySelector(".gtp").title = cleanText(ask.top, 600);
    // a click meant for something else must not land here: the button counts from half a second after it appeared
    b.onclick = e => {
      if (!e.isTrusted || performance.now() - from < CLICK_GUARD_MS || b.disabled) return;
      b.disabled = true;
      J({ t: "gitTrust", nonce: ask.nonce });
    };
    box.appendChild(w);
  };
  // the start form of a watcher: at the level "safe" Chilli compares the code with what you approved, which needs git
  let form = null;
  window.gitTrustForm = (box, folders) => {
    const f = (form = { box, folders, on: true });
    box.textContent = "";
    f.ask = () => {
      const c = f.on ? folders() : [];
      if (c.length) J({ t: "gitAskFor", cwds: c.slice(0, FORM_FOLDERS) });
      else box.textContent = "";
    };
    f.ask();
    return f;
  };
  let list = null,
    page = null;
  function draw() {
    if (!page) return;
    const l = page.querySelector(".gtl");
    l.textContent = "";
    if (!list) {
      l.append(el("p", "note", "Loading\u2026"));
      return;
    }
    if (!list.length) {
      l.append(el("p", "note", "No folders yet. Open the file explorer, choose Changes and allow a folder there."));
      return;
    }
    for (const it of list) {
      const r = el("div", "sr"),
        t = el("div", "stx"),
        n = cleanText(it.top, 600);
      t.append(el("b", "", leaf(n)), el("small", "", n));
      t.title = n;
      const b = el("button", "pill danger", "Remove");
      b.setAttribute("aria-label", "Remove " + n);
      b.onclick = () => {
        b.disabled = true;
        J({ t: "gitTrustRemove", top: it.top });
      };
      r.append(t, b);
      l.append(r);
    }
  }
  settingsSections.splice(
    settingsSections.findIndex(s => s[0] === "keys"),
    0,
    ["git", "Git folders"],
  );
  settingsPages.git = () => {
    page = el("div");
    page.append(
      el("h3", "", "Git folders"),
      el(
        "p",
        "note",
        "Chilli runs git only in these folders, to list changes. You add a folder in the explorer's Changes tab. Remove one and Chilli asks again.",
      ),
      el("div", "gtl"),
    );
    list = null;
    draw();
    J({ t: "gitTrustList" });
    return page;
  };
  const r0 = route;
  route = function (o) {
    if (o && o.t === "gitAskFor") {
      if (form && form.on) {
        form.box.textContent = "";
        for (const a of Array.isArray(o.asks) ? o.asks : [])
          if (a && typeof a.top === "string")
            gitTrustAsk(
              form.box,
              a,
              "Let Chilli check for changed code here? Without it the watcher asks you before every test run.",
            );
      }
      return;
    }
    if (o && o.t === "gitTrustList") {
      list = Array.isArray(o.items) ? o.items.filter(x => x && typeof x.top === "string") : [];
      draw();
      if (EX.panel === "changes" && EX.root) exGit();
      return;
    }
    if (o && o.t === "gitTrusted") {
      if (!o.ok) toast("Not allowed: " + cleanText(o.why || "", 200), "err");
      if (form && form.on && form.box.isConnected) form.ask();
      if (EX.root) exGit();
      return;
    }
    return r0.apply(this, arguments);
  };
})();
