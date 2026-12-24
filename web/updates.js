// Updates: the "Update" chip, Settings > Updates with every published version, and "Restart and update".
// Window side: app/UpdateHost.cs. The check asks GitHub once a day; "updates": { "check": false } or the switch turns it off.
(function () {
  "use strict";
  if (!DEFAULTS.updates) DEFAULTS.updates = { check: true };
  if (!CFG.updates) CFG.updates = { ...DEFAULTS.updates };
  const el = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt != null) e.textContent = txt;
    return e;
  };
  const btn = (cls, txt, fn, title) => {
    const b = el("button", cls, txt);
    b.type = "button";
    b.onclick = fn;
    if (title) b.title = title;
    return b;
  };
  const RELEASES = "https://github.com/AbishekMahi/chilli-terminal/releases",
    HOUR_MS = 36e5,
    DAY_MS = 24 * HOUR_MS,
    FIRST_CHECK_MS = 15000;
  const VER = /^\d{1,5}\.\d{1,5}\.\d{1,5}$/;
  const newer = (a, b) => {
    if (!VER.test(a) || !VER.test(b)) return false;
    const x = a.split(".").map(Number),
      y = b.split(".").map(Number);
    for (let i = 0; i < 3; i++) if (x[i] !== y[i]) return x[i] > y[i];
    return false;
  };
  let list = [],
    mine = "",
    error = "",
    loading = false,
    step = null,
    box = null,
    asked = false,
    started = false;
  const latest = () => (list.length && newer(list[0].version, mine) ? list[0] : null);

  function check(byHand) {
    if (loading) return;
    loading = true;
    asked = !!byHand;
    store.set("updCheck", Date.now());
    draw();
    J({ t: "update", op: "list" });
  }
  function auto() {
    if (CFG.updates && CFG.updates.check !== false && Date.now() - (+store.get("updCheck", 0) || 0) > DAY_MS)
      check(false);
  }
  function onList(o) {
    loading = false;
    mine = String(o.version || "");
    error = o.ok ? "" : String(o.error || "The check did not work.");
    if (o.ok) list = (Array.isArray(o.list) ? o.list : []).filter(r => r && VER.test(r.version));
    const n = latest();
    if (n && !asked && store.get("updSaid", "") !== n.version) {
      store.set("updSaid", n.version);
      toast("Chilli " + n.version + ' is out. Click "Update" at the bottom to install it.', "ok");
    }
    chip();
    draw();
  }

  function chip() {
    const n = latest();
    let c = $("#cUpdate");
    if (!n && !step) {
      if (c) c.remove();
      return;
    }
    if (!c) {
      c = btn("chip", "", () => (step ? openSettings("updates") : ask(latest())));
      c.id = "cUpdate";
      $("#sPlus").after(c);
    }
    c.textContent = step ? stepText() : "Update to " + n.version;
    c.title = step ? "Click to see the versions" : "A new version of Chilli is ready to install";
  }
  const stepText = () =>
    step.step === "download"
      ? "Downloading " + step.percent + "%"
      : step.step === "install"
        ? "Installing…"
        : "Restarting…";

  function ask(r) {
    if (!r || step) return;
    if (Os.mac) {
      window.open(RELEASES, "_blank");
      return;
    }
    const back = !newer(r.version, mine);
    choose(
      (back ? "Go back to version " : "Update to version ") + r.version + "?",
      "Chilli downloads this version, checks it, then closes and opens its window again. Your sessions keep running.",
      [
        ["Later", null],
        [
          back ? "Restart and go back" : "Restart and update",
          "go",
          () => {
            step = { step: "download", percent: 0 };
            chip();
            draw();
            J({ t: "update", op: "install", version: r.version });
          },
        ],
      ],
    );
  }
  function onStep(o) {
    if (o.step === "failed") {
      step = null;
      toast("The update did not work. " + (o.error || "") + " You still have the version you had.", "err");
    } else step = { step: String(o.step), percent: +o.percent || 0 };
    chip();
    draw();
  }

  /* ---------- Settings > Updates ---------- */
  function draw() {
    if (!box || !box.isConnected) return;
    box.textContent = "";
    const n = latest(),
      head = el(
        "p",
        "note",
        step
          ? stepText()
          : loading
            ? "Looking for new versions…"
            : error
              ? error
              : !list.length
                ? "No check yet."
                : n
                  ? "Version " + n.version + " is out. You have " + mine + "."
                  : "You have the newest version (" + mine + ").",
      );
    head.setAttribute("role", "status");
    const acts = el("div", "sacts"),
      again = btn("pill", "Check now", () => check(true));
    again.disabled = loading || !!step;
    if (n && !step) acts.append(btn("pill go", Os.mac ? "Open the download page" : "Restart and update", () => ask(n)));
    acts.append(
      again,
      btn("pill", "Open on GitHub", () => window.open(RELEASES, "_blank"), "Opens the releases page in your browser"),
    );
    box.append(head, acts);
    if (!list.length) return;
    const l = el("div", "uplist");
    for (const r of list) {
      const d = el("details"),
        s = el("summary");
      d.open = r === list[0];
      s.append(el("b", "", r.version), el("span", "", r.date || ""));
      if (r.downloads > 0)
        s.append(el("span", "", r.downloads === 1 ? "1 download" : (+r.downloads).toLocaleString("en") + " downloads"));
      if (r.version === mine) s.append(el("em", "", "You have this one"));
      d.append(s, notes(r.notes));
      if (r.version !== mine && r.setup && !Os.mac && !step)
        d.append(
          btn("pill", newer(r.version, mine) ? "Install this version" : "Go back to this version", () => ask(r)),
        );
      l.append(d);
    }
    box.append(l);
  }
  // release notes as plain text: headings and list items only, nothing in them can become a link or a picture
  function notes(t) {
    const b = el("div", "upnotes");
    let ul = null;
    for (const line of String(t || "No notes.").split("\n")) {
      const s = line.trim();
      if (!s) {
        ul = null;
        continue;
      }
      const plain = s
        .replace(/^#+\s*/, "")
        .replace(/^[-*]\s+/, "")
        .replace(/\*\*|`/g, "");
      if (/^[-*]\s/.test(s)) {
        if (!ul) {
          ul = el("ul");
          b.append(ul);
        }
        ul.append(el("li", "", plain));
      } else {
        ul = null;
        b.append(el(/^#/.test(s) ? "h4" : "p", "", plain));
      }
    }
    return b;
  }
  settingsSections.splice(
    settingsSections.findIndex(s => s[0] === "keys"),
    0,
    ["updates", "Updates"],
  );
  settingsPages.updates = () => {
    const w = el("div");
    w.append(el("h3", "", "Updates"));
    const sw = el("button", "tg" + (CFG.updates.check !== false ? " on" : ""));
    sw.append(el("i"));
    sw.setAttribute("role", "switch");
    sw.setAttribute("aria-label", "Look for new versions");
    const on = () => CFG.updates.check !== false;
    sw.setAttribute("aria-checked", String(on()));
    sw.onclick = () => {
      setPrefExt("updates.check", !on());
      sw.classList.toggle("on", on());
      sw.setAttribute("aria-checked", String(on()));
    };
    const r = el("div", "sr"),
      t = el("div", "stx");
    t.append(
      el("b", "", "Look for new versions"),
      el("small", "", "Asks GitHub once a day. Nothing is installed without your click."),
    );
    r.append(t, sw);
    box = el("div");
    w.append(r, box);
    setTimeout(() => {
      draw();
      if (!list.length && !loading && !error) check(true);
    }, 0);
    return w;
  };

  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "updateList") return onList(o);
    if (o && o.t === "updateStep") return onStep(o);
    if (o && o.t === "hostInfo" && o.version) mine = o.version;
    const r = route0.apply(this, arguments);
    if (o && o.t === "config" && !started) {
      started = true;
      setTimeout(auto, FIRST_CHECK_MS);
      setInterval(auto, HOUR_MS);
    }
    return r;
  };
  window.Updates = {
    newer,
    notes,
    check,
    get state() {
      return { list, mine, error, step };
    },
  };
})();
