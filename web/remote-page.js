/* Settings > Phone: choosing how the phone connects, the password, the code to scan and the list of phones. Loaded by remote.js
   when the page is opened the first time. Texts from the program, phones and sessions are shown as plain text only. */
window.PhonePage = (function () {
  "use strict";
  const A = window.PhoneAccess;
  const el = window.PageExtras.el;
  const send = A.send;
  const DEFAULT_PORT = 47821;
  const DEFAULT_MINUTES = 120;
  const DASHBOARD = "https://one.dash.cloudflare.com/";
  const GET_TAILSCALE = "https://tailscale.com/download";
  const TAILSCALE_ADMIN = "https://login.tailscale.com/admin/machines";

  // facts: account, address, where it works, how fast
  const WAYS = {
    tail: {
      name: "Tailscale, only my devices",
      what: "Nobody else can open the address. Your phone needs the Tailscale app.",
      facts: ["Free account", "Address stays", "Works anywhere", "Ready in seconds"],
    },
    funnel: {
      name: "Tailscale, public address",
      what: "Nothing to install on the phone. Anyone can open the page, but not get past the code and password.",
      facts: ["Free account", "Address stays", "Works anywhere", "First time up to 10 minutes, then seconds"],
    },
    quick: {
      name: "Free Cloudflare address",
      what: "Nothing to sign up for and nothing to install on the phone.",
      facts: ["No account", "New address after Chilli closes", "Works anywhere", "Ready in seconds, at times minutes"],
    },
    own: {
      name: "My own address",
      what: "For people with a domain: your own Cloudflare tunnel or your own server.",
      facts: ["Your own domain", "Address stays", "Works anywhere", "Ready in seconds"],
    },
  };
  const DELIVERS = { tunnel: "Cloudflare", quick: "Cloudflare", server: "Your server" };

  let box = null; // the element of the page while it is open
  let drawn = "";
  let wantCode = false; // show a code as soon as there is an address
  let target = null; // the session to open on the phone
  let changingPassword = false;
  let changingToken = false;
  let detailsOpen = false;
  let passwordError = null;

  const state = () => A.state;
  const saved = (key, fallback) => {
    const v = store.get(key, fallback);
    return v == null ? fallback : v;
  };
  const isTailscale = mode => mode === "tail" || mode === "funnel";
  const tail = () => state().tail || { here: false, step: "" };
  // tail | funnel | quick | tunnel | server. Without a choice yet: the best one that works without more steps
  const mode = () => saved("phoneMode", tail().here ? "tail" : "quick");
  const wayOf = m => (m === "tunnel" || m === "server" ? "own" : WAYS[m] ? m : "quick");
  const order = () => (tail().here ? ["tail", "funnel", "quick", "own"] : ["quick", "tail", "funnel", "own"]);
  const address = () => {
    const s = state();
    if (s.mode === "local") return s.port ? "http://127.0.0.1:" + s.port : "";
    return s.host ? "https://" + s.host : "";
  };
  const targetTab = () => (target && tabs.includes(target) && !target.ended && !target.machine ? target : null);
  const targetName = () => "“" + cleanText(tabTitle(targetTab()), 60) + "”";

  /* ---------------- small parts ---------------- */
  const group = (cls, ...parts) => {
    const e = el("div", cls);
    e.append(...parts.filter(Boolean));
    return e;
  };
  const row = (label, note, control) => {
    const text = group("stx", el("b", "", label), note && el("small", "", note));
    return group("sr", text, control);
  };
  const button = (label, onClick, cls) => {
    const b = el("button", "pill" + (cls ? " " + cls : ""), label);
    b.type = "button";
    b.onclick = onClick;
    return b;
  };
  const webButton = (label, url, cls) => button(label, () => window.open(url, "_blank"), cls);
  const copyButton = (label, text, done) =>
    button(label, () => {
      J({ t: "copy", text });
      toast(done);
    });
  const input = (key, fallback, label, example) => {
    const i = document.createElement("input");
    i.type = "text";
    i.className = "rin";
    i.value = saved(key, fallback);
    i.placeholder = example || "";
    i.spellcheck = false;
    i.setAttribute("aria-label", label);
    i.onkeydown = e => e.stopPropagation();
    i.oninput = () => store.set(key, i.value.trim());
    return i;
  };
  const secretInput = (label, hint, maxLength) => {
    const i = document.createElement("input");
    i.type = "password";
    i.className = "rin";
    i.maxLength = maxLength;
    i.autocomplete = "new-password";
    i.placeholder = hint;
    i.setAttribute("aria-label", label);
    i.onkeydown = e => e.stopPropagation();
    return i;
  };
  const select = (key, fallback, label, options, onChange) => {
    const s = document.createElement("select");
    s.setAttribute("aria-label", label);
    for (const [value, text] of options) {
      const o = el("option", "", text);
      o.value = value;
      s.append(o);
    }
    s.value = String(saved(key, fallback));
    s.onchange = () => {
      store.set(key, s.value);
      if (onChange) onChange();
    };
    return s;
  };
  const qr = (link, label) => {
    const canvas = document.createElement("canvas");
    try {
      ChilliQR.draw(canvas, link, 4);
      canvas.setAttribute("role", "img");
      canvas.setAttribute("aria-label", label);
    } catch (e) {
      return el("small", "", "The code could not be drawn. Use Copy link.");
    }
    return group("qr", canvas);
  };
  const steps = list => {
    const ol = el("ol", "psteps");
    for (const text of list) ol.append(el("li", "", text));
    return ol;
  };

  /* ---------------- password ---------------- */
  function passwordForm(first) {
    const form = el("form", "pairbox ppass");
    const one = secretInput("Phone password", "At least 6 characters", 64);
    const two = secretInput("Phone password again", "Type it again", 64);
    const error = el("small", "err");
    error.setAttribute("role", "alert");
    const save = button("Save password", null, "go");
    save.type = "submit";
    const cancel =
      !first &&
      button("Cancel", () => {
        changingPassword = false;
        redraw();
      });
    form.onsubmit = e => {
      e.preventDefault();
      if (one.value !== two.value) {
        error.textContent = "The two are not the same.";
        return;
      }
      passwordError = error;
      send("setPass", { p: one.value });
      one.value = two.value = "";
    };
    form.append(
      el("b", "", first ? "First, choose a password for your phone" : "New phone password"),
      el(
        "small",
        "",
        first
          ? "Every phone needs it on top of the code, and again after a pause. So a link or a borrowed phone alone opens nothing."
          : "Every phone has to type the new one.",
      ),
      one,
      two,
      error,
      group("phctl", save, cancel),
    );
    if (!first) setTimeout(() => one.focus(), 0);
    return form;
  }

  /* ---------------- choosing a way ---------------- */
  function wayCards() {
    const list = el("div", "pways");
    list.setAttribute("role", "radiogroup");
    list.setAttribute("aria-label", "How your phone connects");
    const chosen = wayOf(mode());
    order().forEach((id, index) => {
      const way = WAYS[id];
      const card = el("label", "pway" + (id === chosen ? " on" : ""));
      const radio = document.createElement("input");
      radio.type = "radio";
      radio.name = "phoneWay";
      radio.value = id;
      radio.checked = id === chosen;
      radio.onchange = () => pickWay(id);
      const title = el("b", "", way.name);
      if (index === 0) title.append(el("span", "ptag", "Recommended"));
      const facts = el("span", "pfacts", way.facts.join(". ") + ".");
      card.append(radio, group("ptext", title, el("small", "", way.what), facts));
      list.append(card);
    });
    return list;
  }

  function pickWay(id) {
    store.set("phoneMode", id === "own" ? saved("phoneOwn", "tunnel") : id);
    if (isTailscale(id)) send("look", { run: true });
    redraw();
    const radio = box && box.querySelector('.pway input[value="' + id + '"]');
    if (radio) radio.focus({ preventScroll: true });
    const next = box && box.querySelector(".pafter");
    if (next) next.scrollIntoView({ block: "nearest" });
  }

  // what is still missing for the chosen way, as one box with the single next step. null = it can start
  function nextStep() {
    const m = mode();
    if (isTailscale(m)) return tailscaleStep(m);
    if (m === "tunnel") return tunnelStep();
    return null;
  }

  function tailscaleStep(m) {
    const t = tail();
    if (t.step === "looking") return row("Asking Tailscale…", "");
    if (!t.step || t.step === "ready") return null;
    const again = cls => button("Check again", () => send("look", { run: true }), cls);
    const command = osT("tailscale up");
    const help = {
      missing: () => [
        steps(
          [
            "Install Tailscale and sign in. A personal account is free.",
            m === "tail" ? "Install the Tailscale app on your phone and sign in with the same account." : "",
            "Come back here and press Check again.",
          ].filter(Boolean),
        ),
        group("phctl", webButton("Get Tailscale", GET_TAILSCALE, "go"), again()),
      ],
      signin: () => [commandLine(command), group("phctl", again("go"))],
      off: () => [commandLine(command), group("phctl", again("go"))],
      approve: () => [group("phctl", webButton("Open Tailscale", TAILSCALE_ADMIN, "go"), again())],
      noname: () => [
        group("phctl", webButton("Open Tailscale", "https://login.tailscale.com/admin/dns", "go"), again()),
      ],
      old: () => [group("phctl", webButton("Get Tailscale", GET_TAILSCALE, "go"), again())],
      taken: () => [
        el("small", "", "This shows what it is. Take it away yourself if you do not need it, or choose another way."),
        commandLine("tailscale serve status"),
        group("phctl", again("go")),
      ],
    }[t.step];
    return group(
      "pairbox pnext",
      el("b", "", cleanText(t.text, 200)),
      ...(help ? help() : [group("phctl", again("go"))]),
    );
  }

  const commandLine = text =>
    group("pcmd", el("span", "", "Or in a session:"), el("code", "", text), copyButton("Copy", text, "Command copied"));

  function tunnelStep() {
    if (state().token && !changingToken) return null;
    const token = secretInput("Tunnel token", "Paste the command or token here", 8192);
    const form = el("form", "pairbox pnext");
    const save = button("Save token", null, "go");
    save.type = "submit";
    form.onsubmit = e => {
      e.preventDefault();
      if (!token.value.trim()) return;
      send("setToken", { token: token.value });
      token.value = "";
      changingToken = false;
    };
    form.append(
      el("b", "", "Connect your Cloudflare tunnel"),
      steps([
        "In the Cloudflare dashboard, create a tunnel of the type cloudflared, only for Chilli: all its names lead to this computer.",
        "Give it your address, with the service http://localhost:" + port() + ".",
        "Copy the command the dashboard shows and paste it here. Chilli keeps only the token, protected for your account.",
      ]),
      token,
      group("phctl", save, webButton("Open Cloudflare", DASHBOARD), changingToken && button("Cancel", cancelToken)),
    );
    return form;
  }
  function cancelToken() {
    changingToken = false;
    redraw();
  }

  /* ---------------- start ---------------- */
  const port = () => +saved("phonePort", DEFAULT_PORT) || DEFAULT_PORT;

  function start(fetch) {
    wantCode = true;
    send("start", {
      mode: mode(),
      port: port(),
      host: saved("phoneHost", ""),
      ssh: saved("phoneSsh", ""),
      minutes: +saved("phoneMinutes", DEFAULT_MINUTES) || DEFAULT_MINUTES,
      fetch,
      awake: keepsAwake(),
      locals: chatsWanted(),
    });
  }
  const keepsAwake = () => saved("phoneAwake", "") === "1";
  function awakeRow() {
    const on = keepsAwake();
    return row(
      "Keep awake while phone access is on",
      osT((on ? "On" : "Off") + ". Only on mains power, so the battery is not drained. The screen can still turn off."),
      button(on ? "Turn off" : "Turn on", () => {
        store.set("phoneAwake", on ? "" : "1");
        send("awake", { on: !on });
        redraw();
      }),
    );
  }

  function connect() {
    const m = mode();
    if ((m === "quick" || m === "tunnel") && !state().helper)
      return window.choose(
        "Download the helper?",
        "This way needs cloudflared, a free program by Cloudflare (" +
          osT("56 MB") +
          ", from github.com). Chilli checks that it is the exact expected file. By using it you accept Cloudflare's terms (cloudflare.com/website-terms).",
        [
          ["Cancel", ""],
          ["Download and connect", "go", () => start(true)],
        ],
      );
    start(false);
  }

  function offRow() {
    const s = state();
    if (s.fetch >= 0)
      return row(
        "Downloading the helper…",
        s.fetch + " %",
        button("Cancel", () => send("stop")),
      );
    const note =
      s.note ||
      (s.kept && mode() === "quick"
        ? "Your address is kept: it is ready again in a moment, with the same link. Nobody can reach this computer through it now."
        : targetTab()
          ? "To open " + targetName() + " on your phone, connect it first."
          : "");
    const parts = [row("Phone access is off", note, button("Connect a phone", connect, "go"))];
    if (s.open && s.note) parts.push(allowBox());
    return group("", ...parts);
  }

  // Tailscale wants the user to allow something on a page of their account first
  const allowBox = () =>
    group(
      "pairbox pnext",
      el("b", "", "Allow it in your Tailscale account"),
      el("small", "", "Tailscale asks this once. Chilli cannot do it for you."),
      group("phctl", webButton("Open Tailscale", state().open, "go")),
    );

  /* ---------------- while it is on ---------------- */
  function onParts() {
    const s = state();
    const ready = !!address();
    const where =
      s.mode === "local"
        ? osT("On: this PC only")
        : s.mode === "tail"
          ? "On: reachable from your Tailscale devices"
          : "On: reachable from the internet";
    const parts = [
      row(
        !ready ? "Connecting…" : s.note ? "Connection lost" : where,
        (s.note || address() || "The code to scan appears here.") + " · switches off in " + A.leftText(s.left),
        button("Stop", () => send("stop"), "danger"),
      ),
    ];
    if (!ready && s.open) parts.push(allowBox());
    const hasPhones = (s.devices || []).length > 0;
    const openTarget = ready && targetTab() && hasPhones;
    if (openTarget) parts.push(sessionBox());
    if (s.link) parts.push(pairBox());
    else if (ready && !openTarget)
      parts.push(
        row(
          "Pair a phone",
          "Shows a code to scan. A new phone can look, not answer.",
          button("Show code", () => send("pair"), "go"),
        ),
      );
    if ((s.connected || []).length)
      parts.push(row("Connected now", s.connected.map(c => cleanText(c.name, 40)).join(", ")));
    return parts;
  }

  function sessionBox() {
    const link = address() + "/#s-" + targetTab().id;
    return group(
      "pairbox",
      el("b", "", "Open " + targetName() + " on your phone"),
      qr(link, "QR code to open this session"),
      el("small", "", "Scan it with a phone that is already connected."),
      group(
        "phctl",
        copyButton("Copy link", link, "Link copied"),
        button("Connect another phone", () => send("pair")),
        button("Done", () => {
          target = null;
          redraw();
        }),
      ),
    );
  }

  function pairBox() {
    const s = state();
    const link = s.link + (targetTab() ? ".s" + targetTab().id : "");
    const time = el("small", "", "This code works once, for ");
    time.append(el("span", "cleft", s.codeLeft + " s"), document.createTextNode(". Do not let others photograph it."));
    const list = steps(
      [
        s.mode === "tail" ? "On your phone, open the Tailscale app and check that it is connected." : "",
        "Open the camera of your phone and point it at this code.",
        "Tap the link that appears.",
        "Tap Connect and type your phone password.",
      ].filter(Boolean),
    );
    const side = group(
      "pside",
      el("b", "", "Pair a phone"),
      list,
      time,
      group(
        "phctl",
        copyButton("Copy link", link, "Link copied. It works once"),
        button("Cancel", () => send("unpair")),
      ),
    );
    return group("pairbox two", qr(link, "QR code to pair a phone"), side);
  }

  /* ---------------- typing in plain shells ---------------- */
  const SHELLS_WARNING = "Anyone with a paired phone and its password can then run any command on this computer.";
  // only a real click here turns it on: never a script, an agent or a phone
  const trusted = () => !!window.event && window.event.isTrusted === true;
  function askShells() {
    if (!trusted()) return;
    window.choose("Type commands in shells?", osT(SHELLS_WARNING + " It ends when phone access stops."), [
      ["Cancel", ""],
      [
        "Turn on",
        "danger",
        () => {
          if (trusted()) send("shells", { on: true });
        },
      ],
    ]);
    // the harmless button has the focus
    setTimeout(() => {
      const cancel = document.querySelector("#cfm button");
      if (cancel) cancel.focus();
    }, 0);
  }
  function shellsRow() {
    const on = !!state().shells;
    return row(
      "Type commands in shells",
      osT((on ? "On. " : "Off. ") + SHELLS_WARNING),
      on ? button("Turn off", () => send("shells", { on: false }), "danger") : button("Turn on…", askShells),
    );
  }

  /* ---------------- chats with local models ---------------- */
  const chatsWanted = () => saved("phoneLocals", "") === "1";
  const CHATS_NOTE =
    "Every paired phone can then read your chats with local models and your own services. Writing needs Allow answers for that phone.";
  function setChats(on) {
    store.set("phoneLocals", on ? "1" : "");
    send("locals", { on });
    redraw();
  }
  function chatsRow() {
    const on = state().on ? !!state().locals : chatsWanted();
    return row(
      "Chats with models on this computer",
      osT((on ? "On. " : "Off. ") + CHATS_NOTE),
      button(on ? "Turn off" : "Turn on", () => trusted() && setChats(!on)),
    );
  }

  /* ---------------- phones ---------------- */
  function askAnswers(id, name) {
    window.choose(
      "Let this phone answer?",
      name +
        osT(
          " could then say yes to what your agents ask, stop a working Claude, and send short messages, photos and files. It also sees the pictures of a chat, such as screenshots; nothing in a picture is hidden. That can change files and run commands on this PC. It ends when phone access stops.",
        ),
      [
        ["Cancel", ""],
        ["Allow answers", "danger", () => send("allow", { id, on: true })],
      ],
    );
    // the harmless button has the focus
    setTimeout(() => {
      const cancel = document.querySelector("#cfm button");
      if (cancel) cancel.focus();
    }, 0);
  }

  function phoneRow(d) {
    const s = state();
    const connected = (s.connected || []).some(c => c.id === d.id);
    const name = cleanText(d.name, 40);
    const answers = d.can
      ? button("Stop answers", () => send("allow", { id: d.id, on: false }))
      : s.on && button("Allow answers…", () => askAnswers(d.id, name));
    return row(
      name + (connected ? " (connected)" : ""),
      (d.can ? "May answer until phone access stops" : "Can look, not answer") +
        (d.lastSeen ? " · last seen " + new Date(d.lastSeen).toLocaleString() : ""),
      group(
        "phctl",
        answers,
        button("Remove", () => send("revoke", { id: d.id }), "danger"),
      ),
    );
  }

  function passwordRow() {
    const s = state();
    const lock =
      s.on &&
      (s.devices || []).length > 0 &&
      button("Lock all phones", () => {
        send("lockAll");
        toast("Every phone has to type the password again");
      });
    const change = button("Change…", () => {
      changingPassword = true;
      redraw();
    });
    return row(
      "Phone password",
      "Asked when a phone connects and after 5 minutes away. Five wrong tries remove the phone.",
      group("phctl", lock, change),
    );
  }

  /* ---------------- fields of the chosen way, and the time ---------------- */
  function ownFields() {
    const kind = select(
      "phoneOwn",
      "tunnel",
      "What you have",
      [
        ["tunnel", "My Cloudflare tunnel"],
        ["server", "My own server"],
      ],
      () => {
        store.set("phoneMode", saved("phoneOwn", "tunnel"));
        redraw();
      },
    );
    kind.value = mode();
    const parts = [
      row("What you have", "", kind),
      row("Address", "The https name, without https://", input("phoneHost", "", "Address", "phone.example.com")),
    ];
    if (mode() === "server")
      parts.push(
        row(
          "ssh login",
          "Leave empty if you connect the server yourself",
          input("phoneSsh", "", "ssh login", "me@example.com"),
        ),
        el(
          "p",
          "note",
          "Your server needs https for this name, passed on to its own 127.0.0.1 with port " +
            port() +
            ". How: docs/REMOTE.md.",
        ),
      );
    else if (state().token && !changingToken)
      parts.push(
        row(
          "Tunnel token",
          "Saved, protected for your account",
          group(
            "phctl",
            button("Replace…", () => {
              changingToken = true;
              redraw();
            }),
            button("Forget", () => send("forgetToken"), "danger"),
          ),
        ),
      );
    return parts;
  }

  function details() {
    const s = state();
    const more = el("details", "padv");
    more.open = detailsOpen;
    more.ontoggle = () => {
      detailsOpen = more.open;
    };
    more.append(el("summary", "", "Time and port"));
    if (s.on) {
      more.append(el("p", "note", "Stop phone access to change these."));
      return more;
    }
    if (s.kept)
      more.append(
        row(
          "Free address",
          "Phones of the old address have to pair again.",
          button("New address", () => send("newAddress")),
        ),
      );
    const portInput = input("phonePort", String(DEFAULT_PORT), "Port");
    portInput.classList.add("pport");
    portInput.inputMode = "numeric";
    more.append(
      row(
        "Switch off after",
        "Phone access ends by itself after this time",
        select("phoneMinutes", String(DEFAULT_MINUTES), "Switch off after", [
          ["60", "1 hour"],
          ["120", "2 hours"],
          ["240", "4 hours"],
          ["480", "8 hours"],
          ["720", "12 hours"],
        ]),
      ),
      row("Port", osT("Used on this PC only. Change it if another program needs it."), portInput),
    );
    return more;
  }

  function trustNote() {
    const s = state();
    const m = s.on ? s.mode : mode();
    const first = osT(
      "What is sent is encrypted between this PC and the phone; the connection in between cannot read it. ",
    );
    const middle = isTailscale(m)
      ? osT("The page itself comes straight from this PC; Tailscale only passes it on, still encrypted. ")
      : (DELIVERS[m] || "Cloudflare") + " delivers the page itself, so you trust it not to change it. ";
    return el(
      "p",
      "note lead",
      first +
        middle +
        "Known kinds of passwords and keys are hidden from phones, but not every secret can be recognised.",
    );
  }

  /* ---------------- the page ---------------- */
  // what the page shows, except the seconds of the code: only a change draws it again, or typed text and open lists were lost
  const signature = () => {
    const s = state();
    return JSON.stringify([
      [s.on, s.mode, s.host, s.note, s.helper, s.kept, s.fetch, s.link, s.open, s.token, s.pass, s.tail],
      [s.devices, s.connected, s.shells, s.locals, Math.ceil((s.left || 0) / 60)],
      [changingPassword, changingToken, wantCode, mode(), targetTab() && targetTab().id],
    ]);
  };

  function draw() {
    const s = state();
    if (!box || !box.isConnected || !(s.tail && s.tail.known)) return; // the order of the ways depends on it
    const now = signature();
    if (now === drawn && box.childElementCount) {
      const seconds = box.querySelector(".cleft");
      if (seconds) seconds.textContent = s.codeLeft + " s";
      return;
    }
    drawn = now;
    const parts = [
      el("h3", "", "Phone access"),
      el(
        "p",
        "note lead",
        "Read your chats, answer questions and send messages, photos and your voice from your phone, on any network.",
      ),
    ];
    // without a password phone access does not start
    if (!s.pass && !s.on) parts.push(passwordForm(true));
    else {
      if (s.on) parts.push(...onParts());
      else {
        const step = s.fetch >= 0 ? null : nextStep();
        parts.push(el("h3", "", "How to connect"), wayCards());
        parts.push(group("pafter", ...(wayOf(mode()) === "own" ? ownFields() : []), step || offRow()));
      }
      parts.push(el("h3", "", "Your phones"));
      if (!(s.devices || []).length) parts.push(el("p", "note lead", "No phones yet."));
      parts.push(...(s.devices || []).map(phoneRow));
      parts.push(chatsRow());
      if (s.on) parts.push(shellsRow());
      if (s.pass) parts.push(changingPassword ? passwordForm(false) : passwordRow());
      parts.push(awakeRow(), details(), trustNote());
    }
    box.replaceChildren(...parts);
  }

  function redraw() {
    drawn = "";
    draw();
  }

  return {
    open(element) {
      box = element;
      changingPassword = changingToken = false;
      redraw();
      send("look", { run: false }); // only whether Tailscale is installed; its program runs after a click
    },
    openSession(tab) {
      target = tab;
      drawn = "";
    },
    // the program told its state again; before = the one until now
    changed(before) {
      const s = state();
      if (wantCode && s.on && address()) {
        wantCode = false;
        if (!target || !(s.devices || []).length) send("pair");
      } else if (wantCode && !s.on && s.note) wantCode = false;
      draw();
      if (before.fetch >= 0 && s.fetch < 0 && s.on) toast("Helper downloaded and checked", "ok");
    },
    passwordSaved(answer) {
      if (answer.ok) {
        changingPassword = false;
        drawn = "";
        toast("Phone password saved", "ok");
      } else if (passwordError && passwordError.isConnected) passwordError.textContent = cleanText(answer.why, 200);
    },
    paired() {
      target = null;
    },
  };
})();
