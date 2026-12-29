// Keep awake, page side. The program decides (app/KeepAwakeHost.cs): this file sends the two settings and which sessions are
// agents or wait for an answer, shows the chip and has the settings page.
(function () {
  "use strict";
  if (!DEFAULTS.keepAwake) DEFAULTS.keepAwake = { on: true, battery: false, screen: false };
  if (!CFG.keepAwake) CFG.keepAwake = { ...DEFAULTS.keepAwake };
  P.awake =
    '<path d="M4 9h12v6a4 4 0 0 1-4 4H8a4 4 0 0 1-4-4z"/><path d="M16 10h2a2.5 2.5 0 0 1 0 5h-2M8 3v3M12 3v3"/>';
  let state = { held: false, why: "idle", n: 0, lid: "", lidOn: false },
    sent = "",
    cfgSeen = false;
  function send(hello) {
    if (!cfgSeen) return;
    const k = CFG.keepAwake || {},
      live = tabs.filter(t => !t.ended && !t.machine);
    const m = {
        t: "awake",
        on: k.on !== false,
        battery: k.battery === true,
        screen: k.screen === true,
        claude: live.filter(t => t.kind === "claude").map(t => t.id),
        asking: live.filter(t => t.asking).map(t => t.id),
      },
      s = JSON.stringify(m);
    if (s === sent && !hello) return;
    sent = s;
    if (hello) m.hello = true;
    J(m);
  }
  const LID = {
    "": "Closing the lid still puts it to sleep.",
    held: "It goes on with the lid closed.",
    battery: "The battery is below 20%, so closing the lid puts it to sleep.",
    stuck: "Chilli could not put the lid setting back, so the computer does not sleep. It tries again every minute.",
    failed: "The system refused to go on with the lid closed.",
  };
  const chip = document.createElement("button");
  chip.className = "chip none";
  chip.id = "cAwake";
  chip.innerHTML = svg("awake");
  const lab = document.createElement("span");
  chip.append(lab);
  chip.onclick = () => openSettings("awake");
  $("#chips").before(chip);
  function draw() {
    const s = state,
      batt = !s.held && s.why === "battery",
      bad = !s.held && s.why === "failed";
    chip.classList.toggle("none", !(s.held || batt || bad || s.lid === "stuck"));
    lab.textContent = s.held || s.lid === "stuck" ? osT("PC stays awake") : osT("PC may sleep");
    const who = s.n === 1 ? "1 session is working" : s.n + " sessions are working";
    chip.title =
      s.lid === "stuck"
        ? LID.stuck
        : s.held
          ? who +
            osT(", so Windows will not go to sleep by itself. ") +
            osT(LID[s.lid] || LID[""]) +
            " Click to change."
          : batt
            ? who + osT(", but the PC runs on battery, so it may go to sleep. Click to change.")
            : who + osT(", but Windows refused to stay awake.");
    chip.setAttribute("aria-label", lab.textContent + ". " + chip.title);
  }
  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "awake") {
      const was = state.lidOn;
      state = {
        held: o.held === true,
        why: String(o.why || ""),
        n: +o.n || 0,
        lid: String(o.lid || ""),
        lidOn: o.lidOn === true,
      };
      draw();
      if (was !== state.lidOn) lidDraw();
      return;
    }
    if (o && o.t === "awakeLid") {
      lidWait = false;
      state.lidOn = o.on === true;
      if (o.problem) toast(cleanText(o.problem, 200), "err");
      lidDraw();
      return;
    }
    const r = route0.apply(this, arguments);
    if (o && o.t === "config") {
      const first = !cfgSeen;
      cfgSeen = true;
      send(first);
    }
    return r;
  };
  const apply0 = window.applyConfig;
  window.applyConfig = function () {
    const r = apply0.apply(this, arguments);
    send();
    return r;
  };
  const draw0 = window.drawCards;
  // drawCards runs on every change of a session's state
  window.drawCards = function () {
    const r = draw0.apply(this, arguments);
    send();
    return r;
  };
  const el = (tag, text) => {
    const e = document.createElement(tag);
    if (text) e.textContent = text;
    return e;
  };
  function row(label, desc, on, key, click) {
    const r = el("div"),
      t = el("div"),
      s = el("button");
    r.className = "sr";
    t.className = "stx";
    t.append(el("b", label), el("small", desc));
    s.className = "tg" + (on ? " on" : "");
    s.append(el("i"));
    s.setAttribute("role", "switch");
    s.setAttribute("aria-label", label);
    s.setAttribute("aria-checked", String(on));
    s.title = on ? "Turn off" : "Turn on";
    s.onclick = click || (() => setPrefExt(key, !on));
    r.append(t, s);
    return r;
  }
  // The program keeps this choice: it changes a setting of the system, so only the user's click counts
  let lidBox = null,
    lidWait = false;
  function lidDraw() {
    if (!lidBox) return;
    const on = state.lidOn;
    const r = row(
      "Also with the lid closed",
      lidWait
        ? "Waiting for the system\u2026"
        : osT(
            "While an agent works, closing the lid does not put the PC to sleep. Do not put it in a bag then: it gets hot. Unplugged, all of this ends below 20% battery.",
          ) + (Os.mac && !on ? " macOS asks for an administrator password once." : ""),
      on,
      "",
      e => {
        if (lidWait || !e.isTrusted) return;
        lidWait = true;
        J({ t: "awakeLid", on: !on });
        lidDraw();
      },
    );
    lidBox.replaceChildren(r);
  }
  settingsSections.splice(
    settingsSections.findIndex(s => s[0] === "keys"),
    0,
    ["awake", "Keep awake"],
  );
  settingsPages.awake = () => {
    const w = el("div"),
      k = CFG.keepAwake || {},
      note = el(
        "p",
        osT(
          "Closing the Chilli window ends all of this. Only the lid switch changes a power setting of the system; Chilli puts it back when the agents are finished.",
        ),
      );
    note.className = "note";
    w.append(
      el("h3", osT("Keep the PC awake")),
      row(
        "Stay awake while an agent works",
        osT(
          "Windows does not go to sleep until all agents are finished or wait for you. The screen can still turn off and lock.",
        ),
        k.on !== false,
        "keepAwake.on",
      ),
      row(
        "Keep the screen on too",
        osT(
          "The screen does not turn off or lock by itself while an agent works. Everybody who walks by can then use the PC.",
        ),
        k.screen === true,
        "keepAwake.screen",
      ),
      row(
        "Also on battery",
        osT("Uses more battery. Off: the PC may sleep while it is unplugged."),
        k.battery === true,
        "keepAwake.battery",
      ),
      (lidBox = el("div")),
      note,
    );
    lidDraw();
    return w;
  };
  window.Awake = {
    get state() {
      return state;
    },
  };
})();
