// Updates: the "Update" chip, Settings > Updates with every published version, and "Restart and update".
// Window side: app/UpdateHost.cs. The check asks GitHub once a day; "updates": { "check": false } or the switch turns it off.
(function () {
  "use strict";
  if (!DEFAULTS.updates) DEFAULTS.updates = { check: true, ahead: true };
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
    started = false,
    ready = "", // downloaded and checked: only the restart is left
    looked = false,
    blocked = "",
    command = "";
  const checking = () => CFG.updates && CFG.updates.check !== false;
  const aheadOn = () => checking() && CFG.updates.ahead !== false;
  const latest = () => (list.length && newer(list[0].version, mine) ? list[0] : null);

  function check(byHand) {
    if (loading) return;
    loading = true;
    asked = !!byHand;
    looked = true;
    store.set("updCheck", Date.now());
    draw();
    J({ t: "update", op: "list", ahead: aheadOn(), hand: !!byHand });
  }
  function auto() {
    // a version that waited since the last start is checked again before it is offered
    const waits = !looked && aheadOn() && !!store.get("updReady", "");
    if (checking() && (waits || Date.now() - (+store.get("updCheck", 0) || 0) > DAY_MS)) check(false);
  }
  function drop() {
    ready = "";
    store.set("updReady", "");
  }
  // once per version, and never again on a later start
  function say(version, text) {
    if (store.get("updSaid", "") === version) return;
    store.set("updSaid", version);
    toast(text, "ok");
  }
  function onReady(o) {
    const v = String(o.version || "");
    if (!aheadOn() || !VER.test(v) || (mine && !newer(v, mine))) return;
    ready = v;
    store.set("updReady", v);
    say(v, "Chilli " + v + ' is ready. Click "Restart to update" at the bottom when it suits you.');
    chip();
    draw();
  }
  function onList(o) {
    loading = false;
    mine = String(o.version || "");
    error = o.ok ? "" : String(o.error || "The check did not work.");
    if (o.ok) {
      list = (Array.isArray(o.list) ? o.list : []).filter(r => r && VER.test(r.version));
      blocked = String(o.blocked || "");
      command = String(o.command || "");
    }
    const n = latest();
    if (o.ok && (blocked || !n || (ready && ready !== n.version))) {
      ready = "";
      if (blocked || !n) drop();
    }
    // with downloads ahead of time the news comes when the version is ready
    if (n && !asked && (blocked || !aheadOn()))
      say(n.version, "Chilli " + n.version + ' is out. Click "Update" at the bottom to install it.');
    chip();
    draw();
  }

  function chip() {
    const n = latest();
    let c = $("#cUpdate");
    if (!n && !step && !ready) {
      if (c) c.remove();
      return;
    }
    if (!c) {
      c = btn("chip", "", () => {
        if (step || blocked) openSettings("updates");
        else if (ready) install(ready);
        else ask(latest());
      });
      c.id = "cUpdate";
      $("#sPlus").after(c);
    }
    c.textContent = step ? stepText() : ready ? "Restart to update to " + ready : "Update to " + n.version;
    c.title = step
      ? "Click to see the versions"
      : ready
        ? "Downloaded and checked. The window restarts; your sessions keep running."
        : "A new version of Chilli is out";
  }
  const stepText = () =>
    step.step === "download"
      ? "Downloading " + step.percent + "%"
      : step.step === "install"
        ? "Installing…"
        : "Restarting…";

  function install(version) {
    if (step) return;
    step = { step: "download", percent: 0 };
    chip();
    draw();
    J({ t: "update", op: "install", version });
  }

  function ask(r) {
    if (!r || step || blocked) return;
    const back = !newer(r.version, mine);
    choose(
      (back ? "Go back to version " : "Update to version ") + r.version + "?",
      "Chilli downloads this version, checks it, then closes and opens its window again. Your sessions keep running.",
      [
        ["Later", null],
        [back ? "Restart and go back" : "Restart and update", "go", () => install(r.version)],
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
                : ready
                  ? "Version " + ready + " is downloaded and checked. You have " + mine + "."
                  : n
                    ? "Version " + n.version + " is out. You have " + mine + "."
                    : "You have the newest version (" + mine + ").",
      );
    head.setAttribute("role", "status");
    const acts = el("div", "sacts"),
      again = btn("pill", "Check now", () => check(true));
    again.disabled = loading || !!step;
    if (n && !step && !blocked)
      acts.append(btn("pill go", "Restart and update", () => (ready === n.version ? install(ready) : ask(n))));
    acts.append(
      again,
      btn("pill", "Open on GitHub", () => window.open(RELEASES, "_blank"), "Opens the releases page in your browser"),
    );
    box.append(head, acts);
    if (blocked) {
      const why = el("p", "note", blocked + (command ? " To update, run this in a terminal: " : ""));
      if (command) why.append(el("code", "", command));
      box.append(why);
    }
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
      if (r.version !== mine && r.setup && !step && !blocked)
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
    const row = (name, note, path, after) => {
      const key = path.split(".")[1];
      const sw = el("button", "tg" + (CFG.updates[key] !== false ? " on" : ""));
      sw.append(el("i"));
      sw.setAttribute("role", "switch");
      sw.setAttribute("aria-label", name);
      const on = () => CFG.updates[key] !== false;
      sw.setAttribute("aria-checked", String(on()));
      sw.onclick = () => {
        setPrefExt(path, !on());
        sw.classList.toggle("on", on());
        sw.setAttribute("aria-checked", String(on()));
        after();
      };
      const line = el("div", "sr"),
        text = el("div", "stx");
      text.append(el("b", "", name), el("small", "", note));
      line.append(text, sw);
      return line;
    };
    // off: a download under way stops and the file goes; on again: the next check fetches it
    const switched = () => {
      if (aheadOn()) {
        if (latest()) check(true); // asked for now, so an earlier failed try does not hold it back
        return;
      }
      drop();
      J({ t: "update", op: "aheadOff" });
      chip();
      draw();
    };
    w.append(
      row(
        "Look for new versions",
        "Asks GitHub once a day. Nothing is installed without your click.",
        "updates.check",
        switched,
      ),
      row(
        "Download new versions ahead of time",
        "Needs the daily check. Not on a metered connection. Updating then takes one click.",
        "updates.ahead",
        switched,
      ),
    );
    box = el("div");
    w.append(box);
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
    if (o && o.t === "updateReady") return onReady(o);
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
      return { list, mine, error, step, ready, blocked };
    },
  };
})();
