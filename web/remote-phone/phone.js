/* Chilli phone page (served by Chilli itself, docs/PHONE-ANYWHERE-DESIGN.txt). Everything goes through an encrypted channel to
   the PC (app/RemoteCrypto.cs has the other half): the relay in between sees neither text nor answers. The QR code gives the
   fingerprint of the PC's key and a one-time code, after the "#", which browsers never send. Data is shown with textContent. */
(function () {
  "use strict";
  const $ = id => document.getElementById(id),
    enc = new TextEncoder(),
    dec = new TextDecoder(),
    V = 2;
  const show = s => {
    for (const id of ["pair", "list", "view"]) $(id).hidden = id !== s;
    $("back").hidden = $("more").hidden = s !== "view";
    $("alerts").hidden = s !== "list";
    $("logo").hidden = s === "view";
    $("dock").hidden = s !== "view";
    if (s !== "view") {
      $("modes").hidden = true;
      $("sub").className = "";
    }
    if (s !== "view") $("latest").hidden = true;
    if (s === "pair") {
      $("title").textContent = "Chilli";
      $("sub").textContent = "";
    }
  };
  const status = t => {
      $("status").textContent = t || "";
    },
    PT = window.PhoneText;
  const say = t => {
    $("pairMsg").textContent = t || "";
  };
  const b64 = buf => {
    let s = "";
    for (const x of new Uint8Array(buf)) s += String.fromCharCode(x);
    return btoa(s);
  };
  const un64 = s => Uint8Array.from(atob(s), c => c.charCodeAt(0));
  const pinOf = async spki =>
    b64(await crypto.subtle.digest("SHA-256", spki))
      .replace(/=+$/, "")
      .replace(/\+/g, "-")
      .replace(/\//g, "_");
  const EC = { name: "ECDSA", namedCurve: "P-256" },
    DH = { name: "ECDH", namedCurve: "P-256" },
    SIGN = { name: "ECDSA", hash: "SHA-256" };

  // the one-time code: read once, then removed from the address bar and the history. ".s5": the session to open after it
  let fresh = null,
    want = null; // want: the session the address asks for
  {
    const m = /^#([\w-]{43})\.([\w-]{22})(?:\.s(\d{1,9}))?$/.exec(location.hash);
    if (m) fresh = { pin: m[1], code: m[2] };
    const s = m ? m[3] : (/^#s-(\d{1,9})$/.exec(location.hash) || [])[1];
    if (s) want = +s;
    if (location.hash) history.replaceState(null, "", location.pathname);
  }
  let me = null,
    line = null,
    cur = null,
    again = null,
    timer = null,
    retry = 0,
    can = false,
    sending = false,
    asked = ""; // me: { id, key, pc }
  let on = null,
    heard = 0; // on: the line that is ready (hello came); before that the PC takes nothing. heard: when it last said something
  const live = () => (line && on === line ? line : null);
  let locked = false,
    away = false,
    passTo = null; // passTo: sends the typed password to the PC that asked for it

  function store(mode, f) {
    return new Promise((res, rej) => {
      const o = indexedDB.open("chilli-phone", 1);
      o.onupgradeneeded = () => o.result.createObjectStore("me");
      o.onerror = () => rej(o.error);
      o.onsuccess = () => {
        const db = o.result,
          t = db.transaction("me", mode),
          r = f(t.objectStore("me"));
        t.oncomplete = () => {
          db.close();
          res(r.result);
        };
        t.onerror = t.onabort = () => {
          db.close();
          rej(t.error);
        };
      };
    });
  }
  const forget = () => {
    me = null;
    return store("readwrite", s => s.delete("me")).catch(() => {});
  };

  /* ---- the encrypted channel ---- */
  // first = what to say when the PC has proved who it is: (transcript) => message. pin: fingerprint the PC's key must have
  function dial(pin, first, onMsg, onClose) {
    const ws = new WebSocket((location.protocol === "https:" ? "wss://" : "ws://") + location.host + "/api/ws");
    ws.binaryType = "arraybuffer";
    let mine,
      e,
      up,
      down,
      nOut = 0,
      nIn = 0,
      step = 0,
      dead = false,
      chainIn = Promise.resolve(),
      chainOut = Promise.resolve();
    const nonce = n => {
      const x = new Uint8Array(12);
      new DataView(x.buffer).setBigUint64(4, BigInt(n));
      return x;
    };
    const end = why => {
      if (dead) return;
      dead = true;
      try {
        ws.close();
      } catch (x) {}
      onClose(why || "");
    };
    // one after the other: the message number must match the order on the wire
    const send = o => {
      chainOut = chainOut
        .then(async () => {
          if (dead || !up) return;
          const c = await crypto.subtle.encrypt(
            { name: "AES-GCM", iv: nonce(nOut++) },
            up,
            enc.encode(JSON.stringify(o)),
          );
          if (!dead && ws.readyState === 1) ws.send(c);
        })
        .catch(() => end());
    };
    ws.onopen = async () => {
      try {
        mine = await crypto.subtle.generateKey(DH, false, ["deriveBits"]);
        e = b64(await crypto.subtle.exportKey("raw", mine.publicKey));
        ws.send(JSON.stringify({ v: V, e }));
      } catch (x) {
        end();
      }
    };
    async function take(data) {
      if (dead) return;
      if (step === 0) {
        step = 1;
        const m = JSON.parse(data),
          spki = un64(m.k);
        if ((await pinOf(spki)) !== pin) return end("pin");
        const t = "chilli-phone-v" + V + "\n" + location.origin + "\n" + e + "\n" + m.e + "\n" + m.k;
        const pc = await crypto.subtle.importKey("spki", spki, EC, false, ["verify"]);
        if (!(await crypto.subtle.verify(SIGN, pc, un64(m.sig), enc.encode("pc\n" + t)))) return end("pin");
        const theirs = await crypto.subtle.importKey("raw", un64(m.e), DH, false, []),
          bits = await crypto.subtle.deriveBits({ name: "ECDH", public: theirs }, mine.privateKey, 256);
        const hk = await crypto.subtle.importKey("raw", bits, "HKDF", false, ["deriveKey"]),
          salt = await crypto.subtle.digest("SHA-256", enc.encode(t));
        const k = (info, use) =>
          crypto.subtle.deriveKey(
            { name: "HKDF", hash: "SHA-256", salt, info: enc.encode(info) },
            hk,
            { name: "AES-GCM", length: 256 },
            false,
            [use],
          );
        up = await k("chilli phone to pc", "encrypt");
        down = await k("chilli pc to phone", "decrypt");
        send(await first(t));
        return;
      }
      if (typeof data === "string") return end();
      onMsg(JSON.parse(dec.decode(await crypto.subtle.decrypt({ name: "AES-GCM", iv: nonce(nIn++) }, down, data))));
    }
    ws.onmessage = ev => {
      chainIn = chainIn.then(() => take(ev.data)).catch(() => end());
    };
    ws.onclose = () => chainIn.then(() => end());
    return { send, close: () => end("mine") };
  }
  const signed = async (key, t, who) =>
    b64(await crypto.subtle.sign(SIGN, key, enc.encode("phone\n" + t + "\n" + who)));

  /* ---- pairing ---- */
  const WHY = {
    code: "This code was already used or is too old. Press Connect a phone in Chilli and scan the new one.",
    full: "Too many phones are paired. Remove one in Chilli, then scan a new code.",
    save: "Chilli could not save this phone. Scan a new code.",
    pass: "The password was not right. Scan a new code to try again.",
    bad: "Pairing failed. Scan a new code.",
  };
  function askPair(text) {
    show("pair");
    say(text);
    passTo = null;
    $("passForm").hidden = true;
    $("pairForm").hidden = !fresh;
    $("pairTitle").textContent = "Connect to your computer";
    if (fresh) {
      $("pairNote").textContent =
        "This phone will see the sessions on your computer. It can answer only after you allow that in Chilli.";
      if (!$("dname").value)
        $("dname").value = /iPhone/.test(navigator.userAgent)
          ? "iPhone"
          : /iPad/.test(navigator.userAgent)
            ? "iPad"
            : /Android/.test(navigator.userAgent)
              ? "Android phone"
              : "My phone";
    }
  }
  // the PC asks for the user's password. It goes only through the encrypted channel, to the PC that has just proved who it is
  function askPass(m, send) {
    locked = false;
    show("pair");
    $("pairForm").hidden = true;
    $("passForm").hidden = false;
    $("pairTitle").textContent = "Chilli is locked";
    $("pairNote").textContent = "Type the phone password you chose in Chilli on your computer.";
    status("");
    say(
      m.wrong ? "That is not the password. " + (m.left === 1 ? "One try is left." : m.left + " tries are left.") : "",
    );
    $("pass").value = "";
    $("passBtn").disabled = false;
    passTo = send;
    try {
      $("pass").focus();
    } catch (e) {}
  }
  function lockedPage() {
    show("pair");
    $("pairForm").hidden = true;
    $("passForm").hidden = false;
    $("pairTitle").textContent = "Chilli is locked";
    $("pairNote").textContent = "Type the phone password you chose in Chilli on your computer.";
    say("");
    status("");
    passTo = null;
    $("passBtn").disabled = false;
  }
  $("passForm").onsubmit = e => {
    e.preventDefault();
    const p = $("pass").value;
    if (!p && !locked) return;
    if (passTo) {
      const f = passTo;
      passTo = null;
      $("passBtn").disabled = true;
      $("pass").value = "";
      say("Checking…");
      f(p);
    } else {
      typed = p;
      $("pass").value = "";
      locked = false;
      say("Connecting…");
      connect();
    }
  };
  let typed = ""; // typed before the line was up: used for the first question only
  const hearPass = (m, l) => {
    const f = p => l.send({ t: "pass", p });
    if (typed && !m.wrong) {
      const p = typed;
      typed = "";
      f(p);
    } else {
      typed = "";
      askPass(m, f);
    }
  };
  async function pair() {
    if (!fresh || $("pairBtn").disabled) return;
    $("pairBtn").disabled = true;
    say("Pairing…");
    const f = fresh;
    let k,
      done = false;
    const over = t => {
      if (done) return;
      done = true;
      $("pairBtn").disabled = false;
      if (t !== null) askPair(t);
    };
    try {
      k = await crypto.subtle.generateKey(EC, false, ["sign", "verify"]);
    } catch (e) {
      return over("This browser cannot make a key.");
    }
    const l = dial(
      f.pin,
      async t => ({
        t: "pair",
        code: f.code,
        name: $("dname").value.trim(),
        key: b64(await crypto.subtle.exportKey("spki", k.publicKey)),
        sig: await signed(k.privateKey, t, "pair"),
      }),
      async m => {
        if (m.t === "pass") hearPass(m, l);
        else if (m.t === "refused") {
          fresh = null;
          over(WHY[m.why] || WHY.bad);
          l.close();
        } else if (m.t === "paired") {
          const mine = { id: String(m.id), key: k.privateKey, pc: f.pin };
          fresh = null;
          try {
            await store("readwrite", s => s.put(mine, "me"));
          } catch (e) {
            say("This browser does not keep the key (private window?). You have to pair again next time.");
          }
          me = mine;
          over(null);
          l.close();
          connect();
        }
      },
      why =>
        over(
          why === "pin"
            ? "This is not the PC that made the code. Nothing was sent. Scan the code in Chilli again."
            : "Chilli did not answer. Is phone access still on?",
        ),
    );
  }

  /* ---- connection ---- */
  function connect() {
    clearTimeout(again);
    if (!me) {
      askPair("");
      return;
    }
    if (line || locked || away) return;
    if ($("passForm").hidden) {
      if ($("pair").hidden === false) show("list");
      status("Connecting…");
    }
    const who = me,
      l = (line = dial(
        who.pc,
        async t => ({ t: "login", id: who.id, sig: await signed(who.key, t, who.id), lock: !!keep("lock", "") }),
        async m => {
          if (line !== l) return;
          heard = Date.now();
          if (m.t === "hello") {
            on = l;
            retry = 0;
            note("lock", "");
            status("");
            can = !!m.can;
            if (!$("pair").hidden) show("list");
            chatAsked = false;
            const go = want !== null ? want : cur;
            want = null;
            if (go !== null) open(go, go === cur ? $("title").textContent : "");
            else list();
            line.send({ t: "list" });
            again1();
            clearInterval(timer);
            timer = setInterval(tick, 1000);
          } else if (m.t === "list") {
            can = !!m.can;
            if (m.list) drawList(m.list);
            else if (cur === null) status("Chilli is busy. Trying again…");
          } else if (m.t === "screen") {
            can = !!m.can;
            if (!m.screen || m.screen.id === cur) num = m.s;
            drawScreen(m.screen);
          } else if (m.t === "chat") {
            chatAsked = false;
            if (m.id === cur) {
              drawChat(m.chat);
              talk = l;
            }
          } else if (m.t === "file" || m.t === "part") sentPart(m);
          else if (m.t === "pic") gotPic(m);
          else if (m.t === "stopped") {
            if (m.id === cur) {
              status(m.ok ? "Stopped." : "Not stopped: Claude is not working any more, or it asks something.");
              setTimeout(() => {
                if (/^(Stopped|Not stopped)/.test($("status").textContent)) status("");
              }, 3000);
            }
          } else if (m.t === "done") done(m);
          else if (m.t === "pass") {
            held = tried = null;
            hearPass(m, l);
          } else if (m.t === "refused" && m.why === "pass") {
            held = tried = null;
            line = null;
            l.close();
            clearInterval(timer);
            locked = true;
            lockedPage();
          } else if (m.t === "refused") {
            line = null;
            l.close();
            clearInterval(timer);
            await forget();
            cur = null;
            status("");
            askPair(fresh ? "" : "This phone is no longer paired. Scan a new code in Chilli.");
          }
        },
        why => {
          if (line !== l) return;
          line = null;
          sending = false;
          clearInterval(timer);
          lost();
          if (!me || locked || away) return;
          if (why === "pin") {
            status("Something else answered instead of your PC. Nothing was sent. Do not continue on this address.");
            return;
          }
          if (passTo) {
            passTo = null;
            $("passBtn").disabled = false;
          }
          status("Disconnected. Trying again…");
          again = setTimeout(connect, Math.min(15000, 300 * Math.pow(2.5, retry++)));
        },
      ));
  }
  // back from another app or the photo picker: a line that does not answer within 3 s is dead, whatever the browser says
  function probe() {
    const l = line,
      t = Date.now();
    l.send({ t: "list" });
    tick();
    setTimeout(() => {
      if (line === l && heard < t && !document.hidden && !pumping) l.close();
    }, 3000);
  }
  window.addEventListener("online", () => {
    if (live()) probe();
    else if (me && !line) {
      retry = 0;
      connect();
    }
  });
  let beat = 0,
    chatAsked = false;
  function tick() {
    if (!live() || (document.hidden && beat % 4)) {
      beat++;
      return;
    }
    beat++;
    if (!document.hidden && Date.now() - heard > 25000) {
      const l = line;
      l.close();
      return;
    } // a line that died without a word: the page connects again
    if (cur !== null) {
      line.send({ t: "screen", id: cur, lite: mode === "chat" && hasChat });
      if (mode === "chat" && !chatAsked && (hasChat || beat % 2)) askChat();
    }
    if (beat % 4 === 0) line.send({ t: "list" });
  }
  function askChat() {
    if (!line || cur === null) return;
    chatAsked = true;
    line.send({ t: "chat", id: cur, have: ver });
  }
  // a page nobody looks at lets go after 5 minutes, so that the PC asks for the password again
  let idle = null;
  const letGo = () => {
    if (!document.hidden || away) return;
    away = true;
    held = null;
    clearTimeout(again);
    if (line) {
      const l = line;
      line = null;
      clearInterval(timer);
      lost();
      l.close();
    }
  };
  document.addEventListener("visibilitychange", () => {
    clearTimeout(idle);
    if (document.hidden) idle = setTimeout(letGo, 5 * 60000);
    else {
      if (away) {
        away = false;
        here();
      }
      if (live()) probe();
      else if (line) {
      } else if (me) {
        retry = 0;
        connect();
      }
      wake();
    }
  });
  // one page of this phone at a time is enough: an older one that nobody looks at makes room
  let bc = null;
  try {
    bc = new BroadcastChannel("chilli-phone");
  } catch (e) {}
  const here = () => {
    try {
      if (bc) bc.postMessage("here");
    } catch (e) {}
  };
  if (bc)
    bc.onmessage = () => {
      if (!document.hidden) return;
      away = true;
      clearTimeout(again);
      if (line) {
        const l = line;
        line = null;
        clearInterval(timer);
        lost();
        l.close();
      }
      status("Chilli is open in another tab.");
    };
  here();

  /* ---- alerts: sound, vibration and the page title, only while the page is open ---- */
  let audio = null,
    lock = null;
  const was = new Map();
  function beep() {
    if (!audio) return;
    try {
      audio.resume();
      for (const [i, f] of [660, 880].entries()) {
        const o = audio.createOscillator(),
          g = audio.createGain(),
          t = audio.currentTime + i * 0.18;
        o.frequency.value = f;
        g.gain.setValueAtTime(0.2, t);
        g.gain.exponentialRampToValueAtTime(0.001, t + 0.17);
        o.connect(g).connect(audio.destination);
        o.start(t);
        o.stop(t + 0.18);
      }
    } catch (e) {}
    try {
      if (navigator.vibrate) navigator.vibrate([150, 80, 150]);
    } catch (e) {}
  }
  async function wake() {
    try {
      if (audio && navigator.wakeLock && !document.hidden) lock = await navigator.wakeLock.request("screen");
    } catch (e) {}
  }
  $("alerts").onclick = () => {
    if (audio) {
      audio.close();
      audio = null;
      if (lock) lock.release().catch(() => {});
      lock = null;
    } else {
      const A = window.AudioContext || window.webkitAudioContext;
      if (!A) {
        status("This browser has no sound.");
        return;
      }
      audio = new A();
      beep();
      wake();
    }
    status(audio ? "Sound is on: this page tells you when a session needs you." : "");
    $("alerts").setAttribute("aria-pressed", String(!!audio));
  };
  function watch(l) {
    let ring = false;
    const ids = new Set();
    for (const s of l) {
      ids.add(s.id);
      if (s.state === "needs you" && was.get(s.id) !== "needs you") ring = true;
      was.set(s.id, s.state);
    }
    for (const id of [...was.keys()]) if (!ids.has(id)) was.delete(id);
    const n = l.filter(s => s.state === "needs you").length;
    document.title = (n ? "(" + n + ") " : "") + "Chilli";
    if (ring) beep();
  }

  /* ---- views ---- */
  const el = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x != null) e.textContent = x;
    return e;
  };
  const keep = (k, d) => {
      try {
        const v = localStorage.getItem("chilli-" + k);
        return v === null ? d : v;
      } catch (e) {
        return d;
      }
    },
    note = (k, v) => {
      try {
        if (v) localStorage.setItem("chilli-" + k, v);
        else localStorage.removeItem("chilli-" + k);
      } catch (e) {}
    };
  // every session has an address (#s-5): the phone's back button, a reload and a shared link work
  function go(id, title) {
    if (cur === id) return;
    history.pushState({ in: 1 }, "", "#s-" + id);
    open(id, title);
  }
  function goList() {
    if (history.state && history.state.in) history.back();
    else {
      history.replaceState(null, "", location.pathname);
      list();
    }
  }
  window.addEventListener("popstate", () => {
    if (/^#[\w-]{43}\./.test(location.hash)) {
      location.reload();
      return;
    }
    const m = /^#s-(\d{1,9})$/.exec(location.hash);
    shut();
    if (!me || !$("pair").hidden) {
      want = m ? +m[1] : null;
      return;
    }
    if (m) open(+m[1], "");
    else list();
  });
  $("back").onclick = goList;
  function list() {
    cur = null;
    asked = "";
    listSig = "";
    quiet();
    status("");
    show("list");
    $("title").textContent = "Chilli";
    $("sub").textContent = "";
    if (line) line.send({ t: "list" });
  }
  let listSig = "",
    shown = null,
    all = [],
    filter = "all";
  const stateOf = s => (["needs you", "working", "finished"].includes(s.state) ? s.state : "");
  function drawList(l) {
    watch(l);
    all = l;
    if (cur !== null) return;
    if (/busy/.test($("status").textContent)) status("");
    const sig = can + filter + JSON.stringify(l);
    if (sig === listSig) return;
    listSig = sig; // a redraw must not swallow a tap
    const n = l.filter(s => s.state === "needs you").length,
      w = l.filter(s => s.state === "working").length;
    $("sub").textContent = n
      ? n + (n === 1 ? " session needs you" : " sessions need you")
      : l.length
        ? "Nothing needs you" + (w ? " · " + w + " working" : "")
        : "";
    for (const b of $("tabs").children) {
      const f = b.dataset.f,
        k = f === "needs you" ? n : f === "working" ? w : 0;
      b.setAttribute("aria-pressed", String(f === filter));
      b.textContent = (f === "all" ? "All" : f === "working" ? "Working" : "Needs you") + (k ? " " + k : "");
    }
    $("mode").textContent = can
      ? "This phone may answer questions."
      : "This phone can look, not answer. You can allow answers in Chilli.";
    const ul = $("sessions"),
      order = { "needs you": 0, finished: 1, working: 2 },
      v = l.filter(s => filter === "all" || s.state === filter);
    ul.textContent = "";
    if (!v.length)
      ul.append(
        el(
          "li",
          "empty",
          !l.length
            ? "No sessions are open in Chilli."
            : filter === "working"
              ? "No session is working."
              : "No session needs you.",
        ),
      );
    for (const s of [...v].sort((a, b) => (order[a.state] ?? 3) - (order[b.state] ?? 3))) {
      const li = el("li"),
        b = el("button"),
        st = stateOf(s),
        c = st.replace(" ", "-");
      b.append(el("span", "dot " + c), el("b", "", String(s.title || "Session")), el("span", "st " + c, st));
      if (s.ask) b.append(el("small", "ask", String(s.ask)));
      b.append(el("small", "", String(s.cwd || "")));
      b.onclick = () => go(s.id, s.title);
      li.append(b);
      ul.append(li);
    }
  }
  for (const b of $("tabs").children)
    b.onclick = () => {
      filter = b.dataset.f;
      listSig = "";
      drawList(all);
    };

  /* ---- one session: the chat (Claude's own record) or the terminal ---- */
  let mode = "chat",
    hasChat = true,
    ver = "",
    sid = "",
    items = [],
    rows = [],
    state = "",
    nodes = new Map(),
    stick = true;
  function open(id, title) {
    if (cur !== id || shown !== id) {
      $("text").value = "";
      held = null;
      att = [];
      drawFiles();
      dropPics();
      ver = sid = state = "";
      items = [];
      rows = [];
      nodes = new Map();
      mode = "chat";
      hasChat = true;
      $("chat").textContent = $("screen").textContent = "";
      $("chat").append(el("p", "empty", "Loading…"));
      quiet();
    }
    const s = all.find(x => x.id === id);
    shown = cur = id;
    asked = "";
    stick = true;
    status("");
    show("view");
    $("title").textContent = String(title || (s && s.title) || "Session");
    $("sub").textContent = "";
    $("ask").hidden = $("reply").hidden = $("ro").hidden = true;
    which();
    fit();
    if (line) {
      line.send({ t: "screen", id });
      askChat();
    }
  }
  function which() {
    const c = mode === "chat" && hasChat;
    $("modes").hidden = !hasChat || !items.length;
    $("chat").hidden = !c;
    $("screen").hidden = c;
    for (const b of $("modes").children) b.setAttribute("aria-pressed", String((b.dataset.m === "chat") === c));
  }
  for (const b of $("modes").children)
    b.onclick = () => {
      mode = b.dataset.m;
      stick = true;
      which();
      toEnd();
      if (line && cur !== null) {
        line.send({ t: "screen", id: cur, lite: mode === "chat" });
        if (mode === "chat") askChat();
      }
    };
  const atEnd = () => innerHeight + scrollY >= document.documentElement.scrollHeight - 80,
    toEnd = () => {
      if (stick) scrollTo(0, document.documentElement.scrollHeight);
      $("latest").hidden = stick || $("view").hidden;
    };
  window.addEventListener(
    "scroll",
    () => {
      stick = atEnd();
      $("latest").hidden = stick || $("view").hidden;
    },
    { passive: true },
  );
  window.addEventListener("resize", () => toEnd()); // the keyboard opens or the phone turns: stay at the newest
  $("latest").onclick = () => {
    stick = true;
    toEnd();
  };
  const RULER = /^\s*[\u2500\u2501\u2550\u254c\u2504\u2508_-]{12,}\s*$/;
  // null: the session is gone or the PC is busy
  function paint(s) {
    seePics();
    if (!s) {
      status("This session is not open in Chilli any more, or Chilli is busy.");
      return;
    }
    if (/not open in Chilli any more/.test($("status").textContent)) status("");
    $("title").textContent = String(s.title || "Session");
    state = stateOf(s);
    $("sub").textContent = state || "ready";
    $("sub").className = state.replace(" ", "-");
    busy();
    if (!Array.isArray(s.lines)) return;
    const l = s.lines.map(String);
    if (l.join("\n") === rows.join("\n")) return;
    rows = l;
    const box = $("screen"),
      f = document.createDocumentFragment();
    for (const x of l) f.append(RULER.test(x) ? el("div", "ru") : PT.raw(el("div"), x));
    box.textContent = "";
    box.append(f);
    toEnd();
  }
  const BUSY = el("div", "busy");
  BUSY.append(el("i"), el("i"), el("i"), "Claude is working");
  function busy() {
    if (state === "working" && items.length) {
      if (!BUSY.isConnected) {
        $("chat").append(BUSY);
        toEnd();
      }
    } else BUSY.remove();
  }
  // files a phone sent stand in the record as paths of the PC's own folder: shown as their names
  const sentText = x =>
    x.replace(/ ?(?:"[^"\n]*|[^\s"]*)phone-files[\\/][0-9a-f]{8}-([\w-]{1,44}\.\w{1,5})"?/g, "\nFile: $1").trim();
  function drawChat(c) {
    if (!c) {
      if (hasChat && !items.length) {
        hasChat = false;
        which();
        toEnd();
      }
      return;
    }
    if (c.same || !Array.isArray(c.items)) return;
    ver = String(c.ver || "");
    sid = /^[0-9a-f-]{36}$/i.test(c.sid || "") ? c.sid : "";
    items = c.items;
    hasChat = true;
    const box = $("chat"),
      old = nodes,
      f = [];
    nodes = new Map();
    let steps = [];
    // a message that did not change keeps its element: open steps stay open, selected text stays selected
    const node = (key, make) => {
      let k = key;
      while (nodes.has(k)) k += "+";
      const n = old.get(k) || make();
      nodes.set(k, n);
      f.push(n);
    };
    const flush = () => {
      if (!steps.length) return;
      const s = steps;
      steps = [];
      node("s" + JSON.stringify(s[0]), () => el("details", "steps"));
      const d = f[f.length - 1];
      if (d.childElementCount !== s.length + 1) {
        const last = s[s.length - 1];
        d.textContent = "";
        d.append(
          el("summary", "", (s.length > 1 ? s.length + " steps · " : "") + last.n + (last.x ? ": " + last.x : "")),
        );
        for (const x of s) {
          const r = el("div");
          r.append(el("b", "", x.n), " " + x.x);
          d.append(r);
        }
      }
    };
    for (const i of items) {
      const x = String(i.x || ""),
        n = String(i.n || "Step");
      if (i.k === "step") {
        steps.push({ n, x });
        continue;
      }
      flush();
      if (i.k === "pic") {
        node("p" + i.p, () => picture(String(i.p), x));
        continue;
      }
      if (i.k === "me") node("m" + x, () => PT.raw(el("div", "me"), sentText(x)));
      else if (i.k === "ai")
        node("a" + x, () => {
          const e = el("div", "ai");
          PT.draw(e, x, copy);
          return e;
        });
      else node("n" + x, () => el("p", "said", x));
    }
    flush();
    if (!f.length) f.push(el("p", "empty", "Nothing has been said in this session yet."));
    box.replaceChildren(...f);
    which();
    busy();
    toEnd();
  }

  /* ---- pictures of the chat: asked for one by one when they come into view, only on a phone that may answer ---- */
  const pics = new Map();
  let picWait = null,
    picCan = null; // key -> { box, url, state: "" | "want" | "gone" }
  const near =
    "IntersectionObserver" in window
      ? new IntersectionObserver(
          l => {
            for (const x of l)
              if (x.isIntersecting) {
                const p = pics.get(x.target.dataset.p);
                if (p && !p.url && !p.state) p.state = "want";
              }
            nextPic();
          },
          { rootMargin: "300px" },
        )
      : null;
  function picture(key, name) {
    const b = el("button", "pic");
    b.type = "button";
    b.dataset.p = key;
    const p = pics.get(key) || { url: "", state: "" };
    p.box = b;
    p.name = name;
    pics.set(key, p);
    drawPic(p);
    if (near) near.observe(b);
    else p.state = p.url ? "" : "want";
    return b;
  }
  function drawPic(p) {
    const b = p.box;
    b.textContent = "";
    b.disabled = !p.url;
    if (p.url) {
      const i = el("img");
      i.alt = p.name;
      i.src = p.url;
      i.onload = toEnd;
      b.append(i);
      b.setAttribute("aria-label", "Open picture: " + p.name);
      b.onclick = () => {
        $("bigI").src = p.url;
        $("bigI").alt = p.name;
        $("bigI").className = "";
        $("big").hidden = false;
        from = b;
        $("bigX").focus({ preventScroll: true });
      };
    }
    b.append(
      el(
        "small",
        "",
        p.url
          ? p.name
          : !can
            ? p.name + ". To see it, press Allow answers for this phone in Chilli: Settings > Phone."
            : p.state === "gone"
              ? p.name + ". It cannot be shown any more."
              : p.name + ". Loading…",
      ),
    );
  }
  function nextPic() {
    const l = live();
    if (picWait || !l || !can || cur === null) return;
    for (const [key, p] of pics)
      if (p.state === "want" && p.box.isConnected) {
        picWait = key;
        l.send({ t: "pic", id: cur, key });
        return;
      }
  }
  function gotPic(m) {
    const key = picWait,
      p = pics.get(key);
    picWait = null;
    if (p && m.key === key && m.id === cur) {
      p.state = "";
      if (typeof m.data === "string") {
        const b = atob(m.data),
          a = new Uint8Array(b.length);
        for (let i = 0; i < b.length; i++) a[i] = b.charCodeAt(i);
        p.url = URL.createObjectURL(new Blob([a], { type: "image/jpeg" }));
      } else p.state = can ? "gone" : "want";
      drawPic(p);
    }
    nextPic();
  }
  function seePics() {
    if (picCan === can) return;
    picCan = can;
    for (const p of pics.values())
      if (!p.url) {
        if (p.state === "gone") p.state = "want";
        drawPic(p);
      }
    nextPic();
  }
  function dropPics() {
    for (const p of pics.values()) {
      if (near) near.unobserve(p.box);
      if (p.url) URL.revokeObjectURL(p.url);
    }
    pics.clear();
    picCan = null;
  }
  $("stop").onclick = () => {
    const l = live();
    if (l && cur !== null) {
      status("Stopping…");
      l.send({ t: "stop", id: cur });
    }
  };
  $("bigX").onclick = shut;
  $("bigI").onclick = () => $("bigI").classList.toggle("full");

  /* ---- copy, share, links: the sheet behind "…" ---- */
  async function copy(t, b) {
    let ok = false;
    try {
      await navigator.clipboard.writeText(t);
      ok = true;
    } catch (e) {
      const x = el("textarea");
      x.value = t;
      document.body.append(x);
      x.select();
      try {
        ok = document.execCommand("copy");
      } catch (y) {}
      x.remove();
    }
    if (b && b.isConnected) {
      const was = b.textContent;
      b.textContent = ok ? "Copied" : "Not copied";
      setTimeout(() => {
        b.textContent = was;
      }, 1500);
    } else status(ok ? "Copied." : "This browser did not allow copying.");
    return ok;
  }
  let from = null;
  function shut() {
    $("big").hidden = true;
    $("bigI").removeAttribute("src");
    if ($("sheet").hidden) return;
    $("sheet").hidden = true;
    if (from)
      try {
        from.focus();
      } catch (e) {}
    from = null;
  }
  $("sheetX").onclick = shut;
  $("sheet").firstElementChild.onclick = shut;
  document.addEventListener("keydown", e => {
    if (e.key === "Escape") shut();
  });
  function linksHere() {
    const m = new Map();
    for (const u of [
      ...items.filter(i => i.k !== "step").flatMap(i => PT.links(i.x || "")),
      ...rows.flatMap(PT.links),
    ]) {
      m.delete(u.href);
      m.set(u.href, u);
    }
    return [...m.values()].reverse().slice(0, 30);
  }
  $("more").onclick = () => {
    if (cur === null) return;
    const B = $("sheetB"),
      url = location.origin + "/#s-" + cur,
      name = $("title").textContent;
    B.textContent = "";
    $("sheetT").textContent = name;
    const add = (t, d, fn) => {
        const b = el("button", "", t);
        b.type = "button";
        if (d) b.append(el("small", "", d));
        b.onclick = fn;
        B.append(b);
      },
      cp = (t, d, v) =>
        add(t, d, () => {
          shut();
          copy(v);
        });
    const next = all.find(s => s.id !== cur && s.state === "needs you");
    if (next)
      add("Next session that needs you", String(next.title || ""), () => {
        shut();
        history.replaceState(history.state, "", "#s-" + next.id);
        open(next.id, next.title);
      });
    if (navigator.share)
      add("Share link to this session", "Opens only on a connected phone, with your password", () => {
        shut();
        navigator.share({ title: name, url }).catch(() => {});
      });
    cp("Copy link to this session", navigator.share ? "" : "Opens only on a connected phone, with your password", url);
    if (sid) {
      cp("Copy session ID", sid, sid);
      cp("Copy command to continue it", "claude --resume " + sid, "claude --resume " + sid);
    }
    cp(
      mode === "chat" && hasChat ? "Copy the chat as text" : "Copy the terminal text",
      "",
      mode === "chat" && hasChat
        ? items
            .filter(i => i.k === "me" || i.k === "ai")
            .map(i => (i.k === "me" ? "You: " : "Claude: ") + i.x)
            .join("\n\n")
        : rows.join("\n"),
    );
    if (!$("screen").hidden) {
      add($("screen").classList.contains("wide") ? "Wrap long lines" : "Do not wrap long lines", "", () => {
        shut();
        note("wide", $("screen").classList.toggle("wide") ? "1" : "");
      });
      add("Bigger text", "", () => size(1));
      add("Smaller text", "", () => size(-1));
    }
    const l = linksHere();
    if (l.length) B.append(el("h3", "", "Links in this session"));
    for (const u of l) {
      const a = u.local ? el("div", "lk", u.href) : PT.link(u.href, u);
      a.className = "lk";
      if (u.local) a.append(el("small", "note", " (only on your computer)"));
      B.append(a);
    }
    from = $("more");
    $("sheet").hidden = false;
    $("sheetX").focus({ preventScroll: true });
  };
  let px = Math.min(20, Math.max(9, +keep("px", 12) || 12));
  const size = d => {
    px = Math.min(20, Math.max(9, px + d));
    $("screen").style.fontSize = px + "px";
    if (d) note("px", String(px));
  };
  size(0);
  if (keep("wide", "")) $("screen").classList.add("wide");

  /* ---- photos and files: made smaller here, sent in pieces through the same encrypted line ---- */
  const STEP = 96 * 1024,
    MOST = 15 * 1024 * 1024,
    FW = {
      not_allowed: "Not allowed",
      kind: "This kind of file is not taken",
      size: "Too big (15 MB at most)",
      many: "Too many files",
      save: "Your computer could not save it",
      heic: "Your computer cannot read this kind of photo (HEIC). Send it as JPEG",
      broken: "Did not arrive whole. Add it again",
    };
  let talk = null; // the line on which this session's chat was last heard: only then its conversation is known for sure
  let held = null,
    tried = null; // held: Send was tapped, it goes out by itself at the first possible moment. tried: the one on its way
  let att = [],
    pumping = false,
    waiter = null;
  const part = (l, o) =>
    new Promise((res, rej) => {
      if (!l || live() !== l) return rej(new Error("lost"));
      waiter = { res, rej };
      l.send(o);
    });
  function sentPart(m) {
    const w = waiter;
    waiter = null;
    if (w) w.res(m);
  }
  function lost() {
    const w = waiter;
    waiter = null;
    if (w) w.rej(new Error("lost"));
    picWait = null;
    for (const a of att) {
      a.key = "";
      a.pc = 0;
    }
    chatAsked = false;
    drawFiles();
  }
  const again1 = () => {
    if (att.length) {
      drawFiles();
      setTimeout(pump, 0);
    }
    nextPic();
  };
  function drawFiles() {
    const ul = $("files");
    ul.textContent = "";
    ul.hidden = !att.length;
    for (const a of att) {
      const li = el("li"),
        x = el("button", "ic", "×");
      x.type = "button";
      x.setAttribute("aria-label", "Remove " + a.name);
      x.onclick = () => {
        att = att.filter(y => y !== a);
        drawFiles();
      };
      if (a.pic) li.append(a.pic);
      li.append(
        el(
          "span",
          a.bad ? "bad" : "",
          a.bad
            ? a.bad + ": " + a.name
            : a.key
              ? a.name
              : (live() ? (a.pc || 0) + " % " : "Waiting for the connection: ") + a.name,
        ),
        x,
      );
      ul.append(li);
    }
    fit();
  }
  async function pump() {
    if (pumping) return;
    pumping = true;
    const l = live();
    try {
      for (let a; l && (a = att.find(x => !x.key && !x.bad));) {
        let m = await part(l, { t: "file", name: a.name, size: a.blob.size }),
          p = 0;
        if (!m.ok) {
          a.bad = FW[m.why] || "Not sent";
          drawFiles();
          continue;
        }
        while (att.includes(a)) {
          const b = await a.blob.slice(p, p + STEP).arrayBuffer();
          m = await part(l, { t: "part", d: b64(b) });
          p += b.byteLength;
          a.pc = Math.floor((p / a.blob.size) * 100);
          if (m.t === "file") {
            if (m.ok) a.key = m.key;
            else a.bad = FW[m.why] || "Not sent";
          }
          drawFiles();
          if (m.t === "file") break;
        }
      }
    } catch (e) {}
    pumping = false;
    if (live() && live() !== l) again1();
  }
  // a photo becomes at most 2000 px and loses the place it was taken at
  async function smaller(file) {
    const apple = /\.hei[cf]$/i.test(file.name) || /^image\/hei[cf]/.test(file.type);
    if ((!apple && !/^image\//.test(file.type)) || file.type === "image/gif") return { name: file.name, blob: file };
    // a kind this browser cannot draw goes as it is: the computer turns an iPhone photo into a jpeg
    let i;
    try {
      i = await createImageBitmap(file, { imageOrientation: "from-image" });
    } catch (e) {
      try {
        i = await createImageBitmap(file);
      } catch (x) {
        return { name: apple && !/\.hei[cf]$/i.test(file.name) ? file.name + ".heic" : file.name, blob: file };
      }
    }
    const k = Math.min(1, 2000 / Math.max(i.width, i.height)),
      png = file.type === "image/png",
      c = el("canvas"),
      t = el("canvas");
    c.width = Math.max(1, Math.round(i.width * k));
    c.height = Math.max(1, Math.round(i.height * k));
    c.getContext("2d").drawImage(i, 0, 0, c.width, c.height);
    t.width = t.height = 64;
    const s = Math.min(i.width, i.height);
    t.getContext("2d").drawImage(i, (i.width - s) / 2, (i.height - s) / 2, s, s, 0, 0, 64, 64);
    i.close();
    const blob = await new Promise(r => c.toBlob(r, png ? "image/png" : "image/jpeg", 0.86));
    if (!blob) throw new Error("picture");
    return { name: file.name.replace(/\.[^.]*$/, "") + (png ? ".png" : ".jpg"), blob, pic: t };
  }
  async function addFiles(list) {
    const id = cur;
    for (const f of [...list]) {
      if (att.length >= 5) {
        status("Five files at most in one message.");
        break;
      }
      let a;
      try {
        a = await smaller(f);
      } catch (e) {
        a = { name: f.name, blob: f, bad: "This picture cannot be read" };
      }
      if (cur !== id) return;
      if (!a.bad && (a.blob.size > MOST || !a.blob.size)) a.bad = a.blob.size ? FW.size : "Empty file";
      att.push(a);
      drawFiles();
    }
    pump();
  }
  $("attach").onclick = () => {
    $("pick").value = "";
    $("pick").click();
  };
  $("pick").onchange = () => addFiles([...$("pick").files]); // emptied before the next pick, not while the files are still read
  $("text").addEventListener("paste", e => {
    const f = e.clipboardData && e.clipboardData.files;
    if (f && f.length) {
      e.preventDefault();
      addFiles(f);
    }
  });
  // null: something is still on its way or was refused
  const ready = () => (att.some(a => !a.key) ? null : att.map(a => a.key));
  const clearFiles = () => {
    att = [];
    drawFiles();
  };

  /* ---- voice: the browser's own speech recognition; the words go into the field, nothing is sent by itself ---- */
  const SR = window.SpeechRecognition || window.webkitSpeechRecognition;
  let ear = null;
  function quiet() {
    const e = ear;
    ear = null;
    $("mic").setAttribute("aria-pressed", "false");
    $("mic").setAttribute("aria-label", "Speak");
    if (e)
      try {
        e.stop();
      } catch (x) {}
  }
  $("mic").onclick = () => {
    if (ear) {
      quiet();
      status("");
      return;
    }
    if (!SR) {
      status("This browser has no voice input. Tap the message field and use the microphone on your keyboard.");
      $("text").focus();
      return;
    }
    const r = new SR(),
      before = $("text").value.trim();
    r.lang = navigator.language || "en-US";
    r.interimResults = true;
    r.continuous = !/Android/.test(navigator.userAgent);
    r.onresult = e => {
      if (ear !== r) return;
      let t = "";
      for (const x of e.results) t += (t && !/\s$/.test(t) ? " " : "") + x[0].transcript.trim();
      $("text").value = ((before ? before + " " : "") + t).slice(0, 500);
      $("text").oninput();
    };
    r.onerror = e => {
      if (ear !== r) return;
      quiet();
      status(
        e.error === "not-allowed" || e.error === "service-not-allowed"
          ? "The browser may not use the microphone. Allow it in the settings of this page, or use the microphone on your keyboard."
          : e.error === "no-speech"
            ? "Nothing was heard. Tap the microphone and speak."
            : "Voice input did not work. Use the microphone on your keyboard.",
      );
    };
    r.onend = () => {
      if (ear === r) {
        quiet();
        if (/^Listening/.test($("status").textContent)) status("");
      }
    };
    ear = r;
    try {
      r.start();
    } catch (e) {
      quiet();
      return;
    }
    $("mic").setAttribute("aria-pressed", "true");
    $("mic").setAttribute("aria-label", "Stop listening");
    status("Listening… Your browser's maker turns the speech into text. Check it, then send.");
  };

  /* ---- the message field: grows with the text, stays above the keyboard ---- */
  function fit() {
    const t = $("text");
    t.style.height = "auto";
    if (t.value) t.style.height = Math.min(132, t.scrollHeight) + "px";
    const none = !t.value.trim() && !att.length;
    $("send").disabled = none;
    $("stop").hidden = !(none && state === "working");
    $("send").hidden = !$("stop").hidden;
    $("held").hidden = !held;
    if (held)
      $("held").textContent =
        q && (q.kind === "tool" || q.kind === "open")
          ? "Goes out right after Claude's question is answered."
          : Date.now() - held.at < 6000
            ? "Sending…"
            : !live()
              ? "Goes out when the connection is back."
              : "Still trying: Claude's field cannot be seen on your computer right now.";
    $("chips").hidden =
      !!(q && (q.kind === "tool" || q.kind === "open")) ||
      !!t.value ||
      !!att.length ||
      state === "working" ||
      document.activeElement !== t;
  }
  for (const x of ["Go on", "Run the tests", "What did you change?", "Explain it in simple words"]) {
    const b = el("button", "", x);
    b.type = "button";
    b.onclick = () => {
      $("text").value = x;
      $("text").oninput();
      $("text").focus();
    };
    b.onpointerdown = b.onmousedown = e => e.preventDefault();
    $("chips").append(b);
  } // the field keeps the keyboard
  $("text").onfocus = $("text").onblur = () => fit();
  $("text").onkeydown = e => {
    if (e.key === "Enter" && !e.shiftKey && !e.isComposing) {
      e.preventDefault();
      $("reply").requestSubmit();
    }
  };
  new ResizeObserver(() => {
    document.documentElement.style.setProperty("--dock", $("dock").offsetHeight + "px");
    toEnd();
  }).observe($("dock"));
  if (window.visualViewport) {
    const f = () => {
      $("dock").style.bottom =
        Math.max(0, Math.round(innerHeight - visualViewport.height - visualViewport.offsetTop)) + "px";
    };
    visualViewport.addEventListener("resize", f);
    visualViewport.addEventListener("scroll", f);
  }

  let num = 0; // the number of the screen shown now: an answer names it, and the PC refuses one for an old screen
  let q = null,
    message = false;
  $("text").oninput = () => {
    held = tried = null;
    fit();
  };
  function drawScreen(s) {
    if (cur === null || (s && s.id !== cur)) return;
    paint(s);
    if (!s) {
      q = null;
      asked = "";
      $("ask").hidden = $("reply").hidden = $("ro").hidden = true;
      return;
    }
    q = s.q || { kind: "none" };
    const tool = q.kind === "tool",
      sig = JSON.stringify([q.kind, tool ? q : 0, can]);
    $("ask").hidden = !tool;
    $("reply").hidden = !(can && (q.kind !== "none" || q.why || state === "working" || held));
    fit();
    letOut();
    const ro =
      q.kind === "open"
        ? "It waits for an answer that can only be given on the PC."
        : ((q.kind === "idle" || (tool && q.full && q.known && !q.sent)) && !can) ||
            (q.kind === "none" && q.why && !can)
          ? "This phone can look, not answer. You can allow answers in Chilli on your computer: Settings > Phone."
          : q.kind === "none" && !q.why && !held && state !== "working"
            ? "No Claude is running here. From the phone you can only look at this terminal."
            : "";
    $("ro").textContent = ro;
    $("ro").hidden = !ro;
    if (sig === asked) return;
    asked = sig;
    if (!tool) return;
    $("q").textContent = String(q.question || "");
    $("about").textContent = [q.tool, q.about, q.note].filter(Boolean).join(" · ");
    $("cmd").textContent = (q.command || []).map(String).join("\n");
    $("cmd").hidden = !(q.command || []).length;
    $("cmd").scrollTop = 0; // never start in the middle of a new command
    const box = $("opts"),
      c = $("cmd"),
      hash = q.hash;
    box.textContent = "";
    const more = q.more ? "Claude's other choices are only on the PC." : "";
    $("askNote").textContent = q.sent
      ? "Answer sent."
      : !q.known
        ? "Chilli cannot confirm that Claude itself asks this. Answer it on the PC."
        : !q.full || !(q.options || []).length
          ? "Not all of it can be answered here. Answer it on the PC."
          : more;
    if (q.sent || !can) return;
    const unread = () => c.scrollHeight - c.scrollTop - c.clientHeight > 4,
      wait = [];
    for (const o of q.options || []) {
      const b = el("button", o.role === "yes" ? "pri" : "", String(o.label));
      b.onclick = () => {
        if (sending || Date.now() < calm) return;
        sending = true;
        message = false;
        status("Sending…");
        line && line.send({ t: "answer", id: cur, s: num, hash, n: o.n });
      };
      b.onpointerdown = b.onmousedown = e => e.preventDefault();
      box.append(b);
      if (o.role !== "no") wait.push(b);
    }
    const calm = Date.now() + 700; // a question that just appeared under the thumb is not answered by that tap
    if (!c.hidden && unread()) {
      for (const b of wait) b.disabled = true;
      $("askNote").textContent = "Scroll to the end of the command first.";
      c.onscroll = () => {
        if (!unread()) {
          for (const b of wait) b.disabled = false;
          $("askNote").textContent = more;
        }
      };
    } else c.onscroll = null;
  }
  function done(m) {
    sending = false;
    if (m.id !== cur) return;
    asked = "";
    $("opts").textContent = ""; // the old buttons go; the next screen draws the question of now
    status(
      m.res === "sent"
        ? "Sent."
        : m.res === "typed"
          ? "Your message was typed but not sent: the session changed. Look at it on the PC."
          : m.res === "late"
            ? "Too late: your answer took too long to arrive, so nothing was sent. Here is what the session shows now."
            : m.res === "unsure"
              ? "Your computer did not answer in time. The message may have gone out: look before you send it again."
              : m.res === "not_allowed"
                ? "This phone may not answer any more."
                : m.res === "bad"
                  ? "That message cannot be sent. It must not start with ! / # or &."
                  : "The session changed, so nothing was sent. Look at it again.",
    );
    if (m.res === "sent")
      setTimeout(() => {
        if ($("status").textContent === "Sent.") status("");
      }, 2500);
    // a tapped Yes or No leaves a half-written message alone; it still belongs to the screen it was begun on
    const mine = message,
      was = tried;
    message = false;
    tried = null;
    if (mine && was && (m.res === "changed" || m.res === "late") && was.n++ < 6) {
      held = was;
      status("");
      fit();
    } // nothing was typed: once more, on the next screen
    if (mine && (m.res === "sent" || m.res === "typed")) {
      $("text").value = "";
      clearFiles();
    }
    if (line) {
      line.send({ t: "screen", id: cur });
      chatAsked = false;
      if (mode === "chat") askChat();
    }
  }
  function submit(h) {
    const text = $("text")
        .value.replace(/\s*\n\s*/g, " ")
        .trim(),
      files = ready();
    if (sending || !can || (!text && !att.length && !(files && files.length))) return;
    if (!files) {
      status("Wait until every file has arrived, or remove it.");
      return;
    }
    h = h || { id: cur, sid, line, at: Date.now(), n: 0 };
    quiet();
    if (!live() || !q || q.kind !== "idle") {
      held = h;
      status("");
      fit();
      return;
    }
    held = null;
    tried = h;
    sending = message = true;
    status("Sending…");
    fit();
    line.send({ t: "reply", id: cur, s: num, hash: q.hash, text, files });
  }
  // A waiting message goes out only when Claude is ready and the newest words of the chat are here. Otherwise the user reads
  // first and sends it by hand.
  function letOut() {
    if (!held || !q || q.kind !== "idle" || sending || !live() || !ready()) return;
    const h = held,
      moved = h.line !== line;
    if (moved && talk !== line) {
      if (!chatAsked) askChat();
      return;
    } // after a new connection: first hear which conversation runs there now
    held = null;
    if (h.id !== cur || (h.sid !== sid && (h.sid || moved)) || (moved && !h.sid) || Date.now() - h.at > 15 * 60000) {
      status("Not sent by itself: the session changed. Look, then send.");
      fit();
      return;
    }
    submit(h);
  }
  $("reply").onsubmit = e => {
    e.preventDefault();
    submit();
  };
  $("pairBtn").onclick = pair;
  $("dname").onkeydown = e => {
    if (e.key === "Enter") pair();
  };
  $("forget").onclick = async () => {
    if (!confirm("Forget this computer? You need a new code from Chilli to connect again.")) return;
    const l = line;
    line = null;
    clearInterval(timer);
    clearTimeout(again);
    if (l) {
      l.send({ t: "forget" });
      setTimeout(() => l.close(), 500);
    }
    await forget();
    cur = null;
    status("");
    askPair("");
  };
  $("lock").onclick = () => {
    const l = line;
    line = null;
    locked = true;
    held = null;
    note("lock", "1");
    clearInterval(timer);
    clearTimeout(again);
    lost();
    if (l) {
      l.send({ t: "lock" });
      setTimeout(() => l.close(), 500);
    }
    cur = null;
    history.replaceState(null, "", location.pathname);
    lockedPage();
  };

  try {
    localStorage.removeItem("chilliRemoteToken"); // left by an old version
  } catch (e) {}
  if (!window.isSecureContext || !window.crypto || !crypto.subtle || !window.indexedDB) {
    show("pair");
    say("This page needs a secure https address. Scan the code in Chilli again.");
  } else
    store("readonly", s => s.get("me"))
      .then(
        r => {
          me = r && r.id && r.key && r.pc ? r : null;
        },
        () => {},
      )
      .then(() => {
        if (fresh && me && me.pc !== fresh.pin) me = null;
        connect();
      });
})();
