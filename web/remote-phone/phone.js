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
    for (const id of ["pair", "list", "chats", "view"]) $(id).hidden = id !== s;
    $("places").hidden = s !== "list" && s !== "chats";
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
    PT = window.PhoneText,
    C = window.PhoneCore;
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
    want = null, // want: the session the address asks for
    wantChat = null; // the chat with a model it asks for: its id, "" = a new one, "list" = the list of chats
  const CHAT_AT = /^#(?:chats|c-(new|[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}))$/,
    chatAt = hash => {
      const m = CHAT_AT.exec(hash);
      return !m ? null : !m[1] ? "list" : m[1] === "new" ? "" : m[1];
    };
  {
    const m = /^#([\w-]{43})\.([\w-]{22})(?:\.s(\d{1,9}))?$/.exec(location.hash);
    if (m) fresh = { pin: m[1], code: m[2] };
    const s = m ? m[3] : (/^#s-(\d{1,9})$/.exec(location.hash) || [])[1];
    if (s) want = +s;
    wantChat = chatAt(location.hash);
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
      if ($("pair").hidden === false) list();
      if (retry < TRIES && !byeSaid) status("Connecting…");
    }
    const who = me,
      l = (line = dial(
        who.pc,
        async t => ({
          t: "login",
          id: who.id,
          sig: await signed(who.key, t, who.id),
          lock: !!keep("lock", ""),
          bye: true,
        }),
        async m => {
          if (line !== l) return;
          heard = Date.now();
          if (m.t === "hello") {
            on = l;
            retry = 0;
            sending = message = false;
            back();
            note("lock", "");
            status("");
            can = !!m.can;
            if (!$("pair").hidden) show("list");
            chatAsked = false;
            const go = want !== null ? want : cur,
              chat = wantChat !== null ? wantChat : go === null && talking ? talking.id : null;
            want = wantChat = null;
            if (chat !== null) {
              if (chat === "list") chatList();
              else openTalk(chat, "");
            } else if (go !== null) open(go, go === cur ? $("title").textContent : "");
            else list();
            line.send({ t: "list" });
            again1();
            clearInterval(timer);
            timer = setInterval(tick, 1000);
          } else if (m.t === "list") {
            can = !!m.can;
            if (m.list) drawList(m.list);
            else if (cur === null && !$("list").hidden) status("Chilli is busy. Trying again…");
          } else if (m.t === "screen") {
            can = !!m.can;
            if (m.screen) m.screen.shell = m.shell;
            if (!m.screen || m.screen.id === cur) num = m.s;
            drawScreen(m.screen);
          } else if (m.t === "chat") {
            chatAsked = false;
            if (m.id === cur) {
              drawChat(m.chat);
              talk = l;
            }
          } else if (m.t === "older") gotOlder(m);
          else if (m.t === "full") gotFull(m);
          else if (m.t === "file" || m.t === "part") sentPart(m);
          else if (m.t === "local") localSaid(m);
          else if (m.t === "shell") shellDone(m);
          else if (m.t === "history") gotHistory(m);
          else if (m.t === "bye") switchedOff();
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
            forgetTalks();
            status("");
            askPair(fresh ? "" : "This phone is no longer paired. Scan a new code in Chilli.");
          }
        },
        why => {
          if (line !== l) return;
          line = null;
          clearInterval(timer);
          lost();
          sending = false;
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
          troubled();
        },
      ));
    quietLine(l);
  }
  /* ---- connection trouble ---- */
  const SILENT_MS = 10000,
    TRIES = 3;
  let byeSaid = false;
  // a line that never says hello is ended, so the next one starts; not while the password is asked for
  function quietLine(l) {
    let since = Date.now();
    const look = () => {
      if (line !== l || on === l) return;
      if (passTo) since = Date.now();
      else if (Date.now() - Math.max(since, heard) >= SILENT_MS) return l.close();
      setTimeout(look, 1000);
    };
    setTimeout(look, 1000);
  }
  // after several failed tries: say what may be wrong, and grey what is old
  function troubled() {
    if (!byeSaid && retry < TRIES) return;
    status(byeSaid ? "Phone access was switched off on your computer." : C.AWAY);
    $("list").className = $("chats").className = $("view").className = "stale";
  }
  function switchedOff() {
    byeSaid = true;
    troubled();
  }
  function back() {
    byeSaid = false;
    $("list").className = $("chats").className = $("view").className = "";
    shellWait = 0;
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
    // one number for this round: the test and the list request below must see the same
    const n = beat++;
    if (!live() || (document.hidden && n % 4)) return;
    if (!document.hidden && Date.now() - heard > 25000) {
      const l = line;
      l.close();
      return;
    } // a line that died without a word: the page connects again
    if (cur !== null) {
      seeScreen();
      if (mode === "chat" && !chatAsked && (hasChat || beat % 2)) askChat();
    }
    talkTick(n);
    if (n % 4 === 0) line.send({ t: "list" });
  }
  // the terminal's lines come only when they differ from the version this page holds
  function seeScreen() {
    const lite = mode === "chat" && hasChat;
    line.send({ t: "screen", id: cur, lite, have: lite ? undefined : screenVer });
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
      followTalk();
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
      history.replaceState(null, "", place === "chats" ? "#chats" : location.pathname);
      list();
    }
  }
  window.addEventListener("popstate", () => {
    if (/^#[\w-]{43}\./.test(location.hash)) {
      location.reload();
      return;
    }
    const m = /^#s-(\d{1,9})$/.exec(location.hash),
      chat = chatAt(location.hash);
    shut();
    if (!me || !$("pair").hidden) {
      want = m ? +m[1] : null;
      wantChat = chat;
      return;
    }
    if (chat === "list") chatList();
    else if (chat !== null) openTalk(chat, "");
    else if (m) open(+m[1], "");
    else list();
  });
  $("back").onclick = goList;
  function list() {
    if (place === "chats") return chatList();
    leaveTalk();
    shellReset();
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
    order0 = "",
    movedAt = 0,
    shown = null,
    all = [],
    filter = "all";
  const stateOf = s => (["needs you", "working", "finished"].includes(s.state) ? s.state : "");
  // a row that just moved under the thumb is not opened by that tap
  const TAP_MS = 600,
    moved = () => Date.now() - movedAt < TAP_MS;
  function nextBar() {
    const n = cur === null && !talking ? null : C.nextNeed(all, cur),
      b = $("next");
    if (n && b.dataset.id !== String(n.id)) movedAt = Date.now();
    b.hidden = !n;
    b.dataset.id = n ? String(n.id) : "";
    b.textContent = n ? "Needs you: " + String(n.title || "Session") : "";
    b.onclick = () => {
      if (moved() || !n) return;
      history.replaceState(history.state, "", "#s-" + n.id);
      open(n.id, n.title);
    };
  }
  function drawList(l) {
    watch(l);
    all = l;
    nextBar();
    if (cur !== null || $("list").hidden) return;
    if (/busy/.test($("status").textContent)) status("");
    const sig = can + filter + JSON.stringify(l.map(s => ({ ...s, waited: C.waited(s.waited) })));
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
    const had = document.activeElement && document.activeElement.dataset && document.activeElement.dataset.id;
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
    const sorted = [...v].sort((a, b) => (order[a.state] ?? 3) - (order[b.state] ?? 3)),
      ids = sorted.map(s => s.id).join();
    if (order0 && order0 !== ids) movedAt = Date.now();
    order0 = ids;
    for (const s of sorted) {
      const li = el("li"),
        b = el("button"),
        st = stateOf(s),
        c = st.replace(" ", "-");
      b.append(el("span", "dot " + c), el("b", "", String(s.title || "Session")), el("span", "st " + c, st));
      if (s.ask) b.append(el("small", "ask", String(s.ask)));
      const more = [C.waited(s.waited), s.model ? "local model: " + s.model : "", String(s.cwd || "")];
      b.append(el("small", "", more.filter(Boolean).join(" · ")));
      b.dataset.id = String(s.id);
      b.onclick = () => {
        if (!moved()) go(s.id, s.title);
      };
      li.append(b);
      ul.append(li);
      if (had === String(s.id)) b.focus({ preventScroll: true });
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
    leaveTalk();
    if (cur !== id || shown !== id) {
      $("text").value = "";
      held = null;
      att = [];
      drawFiles();
      dropPics();
      ver = sid = state = "";
      chatReset();
      items = [];
      rows = [];
      nodes = new Map();
      mode = "chat";
      hasChat = true;
      unsure = null;
      shellReset();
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
    nextBar();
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
        seeScreen();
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
      stick = atEnd() && !detached;
      $("latest").hidden = stick || $("view").hidden;
      if (scrollY < 60 && cur !== null && !$("chat").hidden) loadOlder();
      if (scrollY < 60 && talking) olderTalk();
    },
    { passive: true },
  );
  window.addEventListener("resize", () => toEnd()); // the keyboard opens or the phone turns: stay at the newest
  $("latest").onclick = () => {
    if (detached) return toNewest();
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
    const row = all.find(x => x.id === cur);
    $("sub").textContent = C.header(s, state, String((row && row.cwd) || ""));
    $("sub").className = state.replace(" ", "-");
    busy();
    if (!Array.isArray(s.lines)) return;
    screenVer = String(s.ver || "");
    const l = s.lines.map(x => (noIcons ? C.stripIcons(x) : String(x)));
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
  let from0 = 0, // where the held items begin in the computer's record; 0 = the start of the conversation
    detached = false, // the newest end was let go while reading far back
    newest = null, // the newest block last heard
    loading = 0, // when an older block was asked for
    outbox = null; // { id, text, state, had }: what was just sent, shown until the record has it
  const fulls = new Map(); // "a:i" -> whole text that was asked for
  function chatReset() {
    from0 = loading = 0;
    detached = false;
    newest = null;
    fulls.clear();
  }
  function drawChat(c) {
    if (shellNow) return; // a plain shell shows its terminal only
    if (!c) {
      if (hasChat && !items.length) {
        hasChat = false;
        which();
        toEnd();
      }
      return;
    }
    if (c.same || !Array.isArray(c.items)) return;
    const next = /^[0-9a-f-]{36}$/i.test(c.sid || "") ? c.sid : "";
    ver = String(c.ver || "");
    if (next !== sid) {
      chatReset();
      items = [];
    }
    sid = next;
    hasChat = true;
    newest = { items: c.items, from: Number(c.from) || 0 };
    if (!detached) {
      const j = C.joinNewest(items, from0, newest.items, newest.from);
      items = j.items;
      from0 = j.from;
    }
    arrived();
    render();
    toEnd();
  }
  /* ---- what was just sent ---- */
  const mineNow = text => ({ id: cur, text, had: C.countMine(items, text, sentText), state: "Sending…" });
  function outboxSay(t) {
    if (!outbox || outbox.id !== cur) return;
    outbox.state = t;
    render();
  }
  // gone as soon as the record has one more of these words than when it was sent
  function outboxCheck() {
    if (outbox && outbox.id === cur && C.countMine(newest ? newest.items : items, outbox.text, sentText) > outbox.had)
      outbox = null;
  }
  const itemKey = i => (i.a === undefined ? "" : i.a + ":" + i.i);
  const textOf = i => fulls.get(itemKey(i)) || String(i.x || "");
  const waitSign = t => el("small", "wait", t);
  function render() {
    outboxCheck();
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
    const more = (key, label, act) =>
      node(key, () => {
        const b = el("button", "earlier", label);
        b.type = "button";
        b.onclick = act;
        return b;
      });
    const mine = (key, x, sign) =>
      node(key, () => {
        const e = PT.raw(el("div", "me"), x);
        if (sign) e.append(waitSign(sign));
        return e;
      });
    if (from0 > 0) more("earlier", "Show earlier messages", loadOlder);
    else if (items.length && items[0].a !== undefined)
      node("start", () => el("p", "said", "Start of the conversation"));
    for (const i of items) {
      const x = textOf(i),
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
      const key = itemKey(i) + x;
      if (i.k === "me") mine("m" + key + (i.w ? "w" : ""), sentText(x), i.w ? "Queued: Claude is still working" : "");
      else if (i.k === "ai")
        node("a" + key, () => {
          const e = el("div", "ai");
          PT.draw(e, x, copy);
          return e;
        });
      else node("n" + key, () => el("p", "said", x));
      if (i.more && !fulls.has(itemKey(i))) more("f" + key, "Show all", () => askFull(i));
    }
    flush();
    if (detached) more("newer", "Show the newest messages", toNewest);
    if (outbox && outbox.id === cur) mine("o" + outbox.state + outbox.text, outbox.text, outbox.state);
    if (!f.length) f.push(el("p", "empty", "Nothing has been said in this session yet."));
    box.replaceChildren(...f);
    which();
    busy();
  }
  const LOAD_MS = 8000;
  function loadOlder() {
    const l = live();
    if (!l || !from0 || !sid || cur === null || Date.now() - loading < LOAD_MS) return;
    loading = Date.now();
    l.send({ t: "older", id: cur, sid, before: from0 });
  }
  // the words being read stay where they are when something is put in above them
  function keepPlace(change) {
    const high = document.documentElement.scrollHeight,
      y = scrollY;
    stick = false;
    change();
    scrollTo(0, y + document.documentElement.scrollHeight - high);
  }
  function gotOlder(m) {
    if (m.id !== cur || m.a !== from0) return;
    loading = 0;
    const c = m.chat;
    if (!c) return status("Earlier messages could not be read. Try again.");
    if (c.changed || c.sid !== sid) return startAgain();
    if (!Array.isArray(c.items)) return;
    keepPlace(() => {
      const j = C.joinOlder(items, from0, c.items);
      items = j.items;
      detached = detached || j.detached;
      from0 = Number(c.from) || 0;
      render();
    });
    if (!c.items.length && from0) loadOlder(); // a stretch with nothing said
  }
  // another conversation runs here now: its newest block is asked for from scratch
  function startAgain() {
    chatReset();
    items = [];
    ver = sid = "";
    stick = true;
    status("The conversation changed. Here is the newest.");
    askChat();
  }
  function askFull(i) {
    const l = live();
    if (l && sid && cur !== null) l.send({ t: "full", id: cur, sid, a: i.a, i: i.i });
  }
  function gotFull(m) {
    if (m.id !== cur) return;
    const c = m.chat;
    if (!c) return status("The whole text could not be read. Try again.");
    if (c.changed || c.sid !== sid) return startAgain();
    fulls.set(m.a + ":" + m.i, String(c.x || ""));
    keepPlace(render);
  }
  function toNewest() {
    detached = false;
    if (newest) {
      items = newest.items;
      from0 = newest.from;
      render();
    }
    stick = true;
    toEnd();
  }

  /* ---- pictures of the chat: asked for one by one when they come into view, only on a phone that may answer ---- */
  const pics = new Map();
  const MAX_PICS = 16; // small versions held at once
  let picWait = null,
    picLarge = false, // what is asked for is the large one
    bigWant = "", // the picture that is open and should get its large version
    picCan = null; // key -> { box, url, large, seen, state: "" | "want" | "gone" }
  const near =
    "IntersectionObserver" in window
      ? new IntersectionObserver(
          l => {
            for (const x of l) {
              const p = pics.get(x.target.dataset.p);
              if (!p) continue;
              p.seen = x.isIntersecting;
              if (p.seen && !p.url && !p.state) p.state = "want";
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
    b.disabled = !p.url && !(can && p.state === "gone");
    if (p.url) {
      const i = el("img");
      i.alt = p.name;
      i.src = p.url;
      b.append(i);
      b.setAttribute("aria-label", "Open picture: " + p.name);
      b.onclick = () => {
        bigWant = p.large ? "" : b.dataset.p;
        $("bigI").src = p.large || p.url;
        $("bigI").alt = p.name;
        $("bigI").className = "";
        $("big").hidden = false;
        from = b;
        $("bigX").focus({ preventScroll: true });
        nextPic();
      };
    } else
      b.onclick = () => {
        p.state = "want";
        drawPic(p);
        nextPic();
      };
    b.append(
      el(
        "small",
        "",
        p.url
          ? p.name
          : !can
            ? p.name + ". To see it, press Allow answers for this phone in Chilli: Settings > Phone."
            : p.state === "gone"
              ? p.name + ". It could not be shown. Try again"
              : p.name + ". Loading…",
      ),
    );
  }
  function nextPic() {
    const l = live();
    if (picWait || !l || !can || cur === null) return;
    if (bigWant && !$("big").hidden) {
      picWait = bigWant;
      picLarge = true;
      bigWant = "";
      l.send({ t: "pic", id: cur, key: picWait });
      return;
    }
    for (const [key, p] of pics)
      if (p.state === "want" && p.box.isConnected) {
        picWait = key;
        picLarge = false;
        l.send({ t: "pic", id: cur, key, small: true });
        return;
      }
  }
  // the ones out of sight are let go first, and load again when they come back
  function trimPics() {
    let held = [...pics.values()].filter(p => p.url).length;
    for (const p of pics.values()) {
      if (held <= MAX_PICS) return;
      if (!p.url || p.seen) continue;
      URL.revokeObjectURL(p.url);
      if (p.large) URL.revokeObjectURL(p.large);
      p.url = p.large = p.state = "";
      held--;
      drawPic(p);
    }
  }
  function gotPic(m) {
    const key = picWait,
      p = pics.get(key);
    picWait = null;
    if (p && m.key === key && m.id === cur) {
      let url = "";
      if (typeof m.data === "string") {
        const b = atob(m.data),
          a = new Uint8Array(b.length);
        for (let i = 0; i < b.length; i++) a[i] = b.charCodeAt(i);
        url = URL.createObjectURL(new Blob([a], { type: "image/jpeg" }));
      }
      if (picLarge) {
        if (url) {
          // one large picture at a time
          for (const x of pics.values()) if (x.large) (URL.revokeObjectURL(x.large), (x.large = ""));
          p.large = url;
          if (!$("big").hidden && $("bigI").alt === p.name) $("bigI").src = url;
        }
      } else {
        p.url = url;
        p.state = url ? "" : can ? "gone" : "want";
        trimPics();
      }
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
      if (p.large) URL.revokeObjectURL(p.large);
    }
    pics.clear();
    picCan = null;
  }
  $("stop").onclick = () => {
    if (talking) return stopTalk();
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
    if (talking) return moreTalk();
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
      mode === "chat" && hasChat ? "Copy the chat as text" : shellNow ? "Copy the output" : "Copy the terminal text",
      "",
      mode === "chat" && hasChat
        ? items
            .filter(i => i.k === "me" || i.k === "ai")
            .map(i => (i.k === "me" ? "You: " : "Claude: ") + textOf(i))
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
  let unsure = null; // a message that was on its way when the line broke
  // the chat now shows it as the newest message of my own: it did go out, so the box is emptied
  function arrived() {
    if (!unsure || unsure.id !== cur || unsure.had || !C.newestIs(items, unsure.text, sentText)) return;
    unsure = null;
    $("text").value = "";
    clearFiles();
    fit();
  }
  function lost() {
    if (sending && message && tried) {
      unsure = tried;
      outboxSay("The connection broke. It may have gone out.");
    }
    shellLost();
    const w = waiter;
    waiter = null;
    if (w) w.rej(new Error("lost"));
    picWait = null;
    for (const a of att) {
      a.key = "";
      a.pc = 0;
    }
    chatAsked = false;
    talkLost();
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
    const id = cur,
      chat = talking;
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
      if (cur !== id || talking !== chat) return;
      if (chat && !C.CHAT_FILE.test(a.name)) a.bad = "The model cannot read this kind of file";
      if (!a.bad && (a.blob.size > MOST || !a.blob.size)) a.bad = a.blob.size ? FW.size : "Empty file";
      att.push(a);
      drawFiles();
    }
    pump();
  }
  $("attach").onclick = () => {
    $("pick").value = "";
    $("pick").accept = talking
      ? "text/*,.pdf,.docx,.xlsx,.pptx,.md,.csv,.json,.log,.xml,.yml,.yaml,.toml,.sql,.py,.js,.ts,.cs,.java"
      : "";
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
      $("text").value = ((before ? before + " " : "") + t).slice(0, talking ? TALK_MAX : 500);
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
    if (talking) return fitTalk();
    const none = !t.value.trim() && !att.length;
    $("send").disabled = none;
    $("stop").hidden = !(none && state === "working");
    $("send").hidden = !$("stop").hidden;
    $("held").hidden = !held && !unsure;
    if (unsure) $("held").textContent = "The connection broke. It may have gone out: look before you send it again.";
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
    if (talking) keepDraft();
    held = tried = unsure = null;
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
    if (typeof shellDraw === "function" && shellDraw(s)) return;
    // Codex and others have no reply from the phone, working or not
    const other = !!s.agent && s.agent !== "claude",
      busyClaude = state === "working" && !other;
    const tool = q.kind === "tool",
      sig = JSON.stringify([q.kind, tool ? q : 0, can]);
    $("ask").hidden = !tool;
    $("reply").hidden = !(can && (q.kind !== "none" || q.why || busyClaude || held));
    fit();
    letOut();
    const ro =
      q.kind === "open"
        ? "It waits for an answer that can only be given on the PC."
        : ((q.kind === "idle" || (tool && q.full && q.known && !q.sent)) && !can) ||
            (q.kind === "none" && q.why && !can)
          ? "This phone can look, not answer. You can allow answers in Chilli on your computer: Settings > Phone."
          : q.kind === "none" && !q.why && !held && !busyClaude
            ? "From the phone you can only look at this terminal."
            : "";
    $("ro").textContent = ro;
    $("ro").hidden = !ro;
    if (sig === asked) return;
    asked = sig;
    $("say").textContent = tool ? "Claude asks: " + String(q.question || "") : "";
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
        // without a live line nothing goes out, and nothing may stay "sending"
        if (sending || Date.now() < calm || !live()) return;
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
    if (mine && typeof outboxSay === "function")
      outboxSay(
        m.res === "sent" || m.res === "typed" || m.res === "unsure"
          ? m.res === "sent"
            ? "Sent"
            : "Look on the computer: it may not have gone out"
          : "Not sent. Your words are still in the box.",
      );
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
    if (talking) return sayTalk();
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
    held = unsure = null;
    h.text = text;
    h.had = typeof C === "object" && C.newestIs(items, text, sentText);
    tried = h;
    sending = message = true;
    // shown at once, so the words are always to be seen
    if (typeof mineNow === "function") {
      outbox = mineNow(text);
      render();
      toEnd();
    }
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
  /* ---- a plain shell: commands and keys. The computer checks everything again (app/PhoneShell.cs) ---- */
  let shellNow = null, // { state, name, on } of the session on screen while it is a plain shell
    shellWait = 0, // the number of the command that is on its way
    shellN = 0,
    shellText = "",
    shellSaid = "",
    noIcons = false,
    iconsAsked = false,
    histAll = null,
    screenVer = "";
  const mine = new Map(); // session -> commands this phone sent; in memory only
  const cmdBox = () => $("shIn");
  function shellReset() {
    shellNow = null;
    shellWait = 0;
    shellSaid = screenVer = "";
    cmdBox().value = "";
    $("shell").hidden = true;
    $("screen").classList.remove("shell");
  }
  // true = this is a plain shell and it is drawn; false = the normal view of a session
  function shellDraw(s) {
    const kind = C.shellKind(s.shell);
    if (!kind) {
      if (shellNow) {
        shellReset();
        mode = "chat";
        hasChat = true;
        which();
      }
      return false;
    }
    if (!shellNow) {
      mode = "term";
      hasChat = false;
      which();
      $("screen").classList.add("shell");
      loadIcons();
    }
    shellNow = s.shell;
    $("ask").hidden = $("reply").hidden = true;
    $("shell").hidden = kind !== "on";
    $("ro").hidden = kind === "on";
    $("ro").textContent = kind === "on" ? "" : C.OFF;
    shellNote();
    return true;
  }
  function shellNote() {
    const run = C.running(shellNow),
      note = [shellSaid, run && run + ". What you send goes to it."].filter(Boolean).join(" ");
    $("shNote").textContent = note;
    $("shNote").hidden = !note;
    cmdBox().placeholder = run ? "Answer " + shellNow.name : "Command";
    $("shGo").disabled = !!shellWait || !cmdBox().value.trim();
  }
  function shellSay(t) {
    shellSaid = t;
    shellNote();
  }
  // the symbols font, only for shells; without it the icons are left out instead of showing as empty boxes
  function loadIcons() {
    if (iconsAsked) return;
    iconsAsked = true;
    const none = () => {
      noIcons = true;
      rows = [];
      screenVer = "";
    };
    if (!document.fonts || !document.fonts.load) return none();
    document.fonts.load('12px "Chilli Symbols"', "\ue0b0").then(f => {
      if (!f.length) none();
    }, none);
  }
  function shellSend(op, more) {
    if (!live() || !shellNow || cur === null) {
      shellSay("Not connected, so nothing was sent.");
      return 0;
    }
    const n = ++shellN;
    line.send({ t: "shell", id: cur, s: num, n, expect: C.expect(shellNow), op, ...more });
    return n;
  }
  function runCommand(many) {
    const text = cmdBox().value;
    if (shellWait || !text.trim()) return;
    const all = C.lines(text);
    if (all.length > 1 && !many) return confirmLines(all);
    const prompt = !C.expect(shellNow),
      n = shellSend("run", { text, many });
    if (!n) return;
    shellWait = n;
    shellText = prompt ? text : ""; // an answer to a program may be a password: not remembered
    shellSay("Sending…");
  }
  function confirmLines(all) {
    const B = sheet("Run " + all.length + " lines?"),
      b = el("button", "pri", "Run " + all.length + " lines");
    b.type = "button";
    b.onclick = () => {
      shut();
      runCommand(true);
    };
    B.append(el("pre", "lines", all.join("\n")), b);
  }
  function shellDone(m) {
    if (m.id !== cur) return;
    const run = m.n === shellWait;
    if (run) shellWait = 0;
    if (m.res !== "sent") shellSay(C.says(m.res));
    else {
      shellSay("");
      if (run) {
        if (shellText) mine.set(cur, C.remember(mine.get(cur) || [], shellText.replace(/\n+$/, "")));
        if (!shellText || cmdBox().value === shellText) cmdBox().value = "";
        growCommand();
        stick = true;
      }
    }
    if (live()) seeScreen();
  }
  function shellLost() {
    if (shellWait) shellSaid = "The connection broke. It may have run: look at the output before you run it again.";
    shellWait = 0;
    if (shellNow) shellNote();
  }
  function sheet(title) {
    const B = $("sheetB");
    B.textContent = "";
    $("sheetT").textContent = title;
    from = document.activeElement;
    $("sheet").hidden = false;
    return B;
  }
  function openHistory() {
    if (!live() || cur === null) return;
    const B = sheet("Recent commands"),
      search = el("input"),
      ul = el("div", "hist");
    search.type = "search";
    search.placeholder = "Search";
    search.setAttribute("aria-label", "Search commands");
    for (const a of ["autocapitalize", "autocorrect", "autocomplete"]) search.setAttribute(a, "off");
    search.oninput = () => drawHistory(ul, search.value);
    B.append(search, el("p", "note", "Tap one to put it into the box. It does not run by itself."), ul);
    histAll = { id: cur, lines: [], ul, search, note: "Loading…" };
    drawHistory(ul, "");
    line.send({ t: "history", id: cur, s: num });
  }
  function gotHistory(m) {
    if (!histAll || m.id !== histAll.id) return;
    histAll.lines = m.res === "ok" && Array.isArray(m.lines) ? m.lines : [];
    histAll.note = m.res === "ok" ? "" : C.says(m.res);
    drawHistory(histAll.ul, histAll.search.value);
  }
  function drawHistory(ul, search) {
    const list = C.history(mine.get(histAll.id) || [], histAll.lines, search);
    ul.textContent = "";
    if (histAll.note) ul.append(el("p", "note", histAll.note));
    else if (!list.length) ul.append(el("p", "empty", search ? "No command matches." : "No commands yet."));
    for (const c of list) {
      const b = el("button", "cmdline", c);
      b.type = "button";
      b.onclick = () => {
        cmdBox().value = c;
        shut();
        growCommand();
        shellNote();
        cmdBox().focus();
      };
      ul.append(b);
    }
  }
  function growCommand() {
    const t = cmdBox();
    t.style.height = "auto";
    if (t.value) t.style.height = Math.min(132, t.scrollHeight) + "px";
  }
  for (const [key, label, name] of C.KEYS) {
    const b = el("button", "", label);
    b.type = "button";
    b.setAttribute("aria-label", name);
    b.onclick = () => shellSend("key", { key });
    b.onpointerdown = b.onmousedown = e => e.preventDefault(); // the keyboard stays open
    $("keys").append(b);
  }
  $("shHist").onclick = openHistory;
  $("shell").onsubmit = e => {
    e.preventDefault();
    runCommand(false);
  };
  cmdBox().oninput = () => {
    shellSaid = "";
    growCommand();
    shellNote();
  };
  cmdBox().onkeydown = e => {
    if (e.key === "Enter" && !e.shiftKey && !e.isComposing) {
      e.preventDefault();
      runCommand(false);
    }
  };
  /* ---- chats with the models of the computer. The computer checks every wish again (docs: the "local" messages) ---- */
  const TALK_MAX = 7900, // a message has room for fewer bytes than that: longer ones go as a file
    FOLLOW_MS = 400,
    ANSWER_MS = 15000,
    waits = new Map(), // number of a question to the computer -> who waits for the answer
    drafts = new Map(), // chat -> what stands in its box
    whole = new Map(); // "id:at" -> whole text that was asked for
  let place = keep("place", "sessions"),
    talking = null, // the open chat: { id, title, items, ver, total, from, live, web, thinking, model, writes, edit, maybe, note }
    asksN = 0,
    known = null, // the last list from the computer: { chats, busy, models, services, web }
    chatsOn = null, // null = not heard yet
    chatsSig = "",
    followTimer = null;
  try {
    for (const [k, v] of JSON.parse(sessionStorage.getItem("chilli-drafts") || "[]")) drafts.set(k, v);
  } catch (e) {}
  const saveDrafts = () => {
    try {
      if (drafts.size) sessionStorage.setItem("chilli-drafts", JSON.stringify([...drafts].slice(-20)));
      else sessionStorage.removeItem("chilli-drafts");
    } catch (e) {}
  };
  function keepDraft() {
    if (talking.edit) return;
    const t = $("text").value;
    drafts.delete(talking.id);
    if (t.trim()) drafts.set(talking.id, t);
    saveDrafts();
  }
  // then hears the answer once; { ok: false, why: "lost" } when the line is gone
  function local(op, more, then) {
    const l = live();
    if (!l) return then({ ok: false, why: "lost" });
    const n = ++asksN;
    const timer = setTimeout(() => {
      if (waits.delete(n)) then({ ok: false, why: "unsure" });
    }, ANSWER_MS);
    waits.set(n, { then, timer });
    l.send({ t: "local", op, n, ...more });
  }
  function localSaid(m) {
    const w = waits.get(m.n);
    if (!w) return;
    waits.delete(m.n);
    clearTimeout(w.timer);
    const before = can;
    can = !!m.can;
    chatsOn = m.on !== false;
    w.then(m);
    if (before !== can && talking) drawTalk();
  }
  function talkLost() {
    const l = [...waits.values()];
    waits.clear();
    clearTimeout(followTimer);
    for (const w of l) {
      clearTimeout(w.timer);
      w.then({ ok: false, why: "lost" });
    }
  }
  function forgetTalks() {
    if (talking) $("text").value = "";
    leaveTalk();
    drafts.clear();
    whole.clear();
    saveDrafts();
    known = chatsOn = null;
    chatsSig = "";
    $("chList").textContent = "";
  }

  /* the list */
  for (const b of $("places").children)
    b.onclick = () => {
      place = b.dataset.p;
      note("place", place === "chats" ? place : "");
      history.replaceState(history.state, "", place === "chats" ? "#chats" : location.pathname);
      list();
      if (place === "sessions" && all.length) drawList(all); // the last ones known, until the computer answers
    };
  const drawPlaces = () => {
    for (const b of $("places").children) b.setAttribute("aria-pressed", String(b.dataset.p === place));
  };
  drawPlaces();
  function chatList() {
    leaveTalk();
    shellReset();
    dropPics();
    cur = null;
    asked = "";
    place = "chats";
    note("place", place);
    quiet();
    status("");
    show("chats");
    drawPlaces();
    listSig = chatsSig = "";
    $("title").textContent = "Chilli";
    $("sub").textContent = "";
    drawChats();
    askChats();
  }
  function askChats(then) {
    const q = $("chSearch").value.trim().slice(0, 80);
    if (!live()) return then && then();
    local("list", q ? { q } : {}, m => {
      if (m.ok && q === $("chSearch").value.trim().slice(0, 80))
        known = {
          chats: Array.isArray(m.chats) ? m.chats : [],
          busy: m.busy || null,
          models: Array.isArray(m.models) ? m.models : [],
          services: Array.isArray(m.services) ? m.services : [],
          web: !!m.web,
        };
      if (!$("chats").hidden) {
        drawChats();
        if (!m.ok && m.why !== "off" && m.why !== "lost") status(C.localSays(m.why));
      }
      if (talking) drawBar();
      if (then) then(m);
    });
  }
  let searchTimer = null;
  $("chSearch").oninput = () => {
    clearTimeout(searchTimer);
    searchTimer = setTimeout(askChats, 300);
  };
  $("chNew").onclick = () => goTalk("", "New chat");
  function goTalk(id, title) {
    history.pushState({ in: 1 }, "", "#c-" + (id || "new"));
    openTalk(id, title);
  }
  // the switch on the computer is off: what to do, in place of the chats
  function offCard() {
    const d = el("div", "card");
    d.append(
      el("h2", "", "Chats are switched off for phones"),
      el(
        "p",
        "note",
        "Here you can read and go on with your chats with the models of your computer. To allow it, open Chilli on your computer, go to Settings > Phone and turn on “Chats with models on this computer”.",
      ),
    );
    return d;
  }
  const timeOf = (t, now) => {
    const d = new Date(t);
    return C.groupOf(t, now) === "Today"
      ? d.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
      : d.toLocaleDateString([], { day: "numeric", month: "short" });
  };
  function drawChats() {
    const now = Date.now(),
      sig = JSON.stringify([can, chatsOn, known && known.chats, known && known.busy, C.groupOf(now - 1, now)]);
    if (sig === chatsSig) return; // a redraw must not swallow a tap
    chatsSig = sig;
    const ul = $("chList"),
      had = document.activeElement && document.activeElement.dataset ? document.activeElement.dataset.c : "";
    $("chTools").hidden = chatsOn === false;
    $("chNew").hidden = !can;
    $("chNote").textContent = chatsOn === false || !known || can ? "" : C.localSays("not_allowed");
    if (chatsOn === false) return ul.replaceChildren(offCard());
    if (!known) return ul.replaceChildren(el("p", "empty", "Loading…"));
    const out = [];
    let group = "",
      row = null;
    for (const c of known.chats) {
      const g = C.groupOf(+c.changed || 0, now);
      if (g !== group) {
        if (row) row.classList.add("last");
        const h = el("h2", "", g);
        out.push(h);
        group = g;
      }
      row = el("div", "row1");
      const title = String(c.title || "Chat"),
        b = el("button", "go");
      b.type = "button";
      b.dataset.c = String(c.id);
      b.append(el("b", "", title));
      b.append(
        c.id === known.busy ? el("small", "working", "answering") : el("small", "", timeOf(+c.changed || 0, now)),
      );
      b.onclick = () => goTalk(String(c.id), title);
      row.append(b);
      if (can) {
        const m = el("button", "ic", "⋯");
        m.type = "button";
        m.setAttribute("aria-label", "More for " + title);
        m.onclick = () => {
          const B = sheet(title);
          manage(B, String(c.id), title);
          $("sheetX").focus({ preventScroll: true });
        };
        row.append(m);
      }
      out.push(row);
    }
    if (row) row.classList.add("last");
    else
      out.push(
        el(
          "p",
          "empty",
          $("chSearch").value.trim()
            ? "No chat has these words."
            : can
              ? "No chats yet. Start one with New chat."
              : "No chats yet.",
        ),
      );
    ul.replaceChildren(...out);
    if (had)
      for (const r of out)
        if (r.firstChild && r.firstChild.dataset && r.firstChild.dataset.c === had)
          r.firstChild.focus({ preventScroll: true });
  }
  const sheetButton = (B, t, d, fn) => {
    const b = el("button", "", t);
    b.type = "button";
    if (d) b.append(el("small", "", d));
    b.onclick = fn;
    B.append(b);
    return b;
  };
  function manage(B, id, title) {
    sheetButton(B, "Rename", "", () => {
      const S = sheet("Rename this chat"),
        i = el("input");
      i.value = title;
      i.maxLength = 80;
      i.setAttribute("aria-label", "Name of the chat");
      const go = () => {
        const text = i.value.trim();
        if (!text) return i.focus();
        shut();
        local("rename", { id, text }, m => {
          if (!m.ok) return status(C.localSays(m.why));
          if (talking && talking.id === id) $("title").textContent = talking.title = text;
          askChats();
        });
      };
      i.onkeydown = e => {
        if (e.key === "Enter") go();
      };
      S.append(i);
      sheetButton(S, "Save", "", go).className = "pri topGap";
      i.focus();
    });
    sheetButton(B, "Delete…", "", () => {
      const S = sheet("Delete this chat?");
      S.append(el("p", "note", "“" + title + "” is deleted on your computer too. It cannot be brought back."));
      sheetButton(S, "Delete", "", () => {
        shut();
        local("delete", { id }, m => {
          if (!m.ok && m.why !== "gone") return status(C.localSays(m.why));
          drafts.delete(id);
          saveDrafts();
          if (talking && talking.id === id) goList();
          else askChats();
          status("Deleted.");
          setTimeout(() => {
            if ($("status").textContent === "Deleted.") status("");
          }, 2500);
        });
      }).className = "topGap";
      $("sheetX").focus({ preventScroll: true });
    });
  }

  /* one chat */
  function openTalk(id, title) {
    if (!talking || talking.id !== id) {
      leaveTalk();
      shellReset();
      dropPics();
      cur = null;
      asked = "";
      q = held = unsure = null;
      att = [];
      chatReset();
      drawFiles();
      const row = known && known.chats.find(c => c.id === id);
      talking = {
        id,
        title: id ? String(title || (row && row.title) || "Chat") : "New chat",
        items: id ? null : [],
        nodes: new Map(),
        web: false,
        thinking: "auto",
        model: null,
        note: "",
      };
      $("text").value = drafts.get(id) || "";
      $("talk").textContent = "";
      quiet();
    }
    stick = true;
    $("text").maxLength = TALK_MAX;
    status("");
    show("view");
    $("back").setAttribute("aria-label", "All chats");
    $("modes").hidden = $("chat").hidden = $("screen").hidden = true;
    $("talk").hidden = $("talkBar").hidden = false;
    $("ask").hidden = $("shell").hidden = $("chips").hidden = $("held").hidden = true;
    $("title").textContent = talking.title;
    nextBar();
    drawTalk();
    if (!known) askChats();
    seeTalk(true);
  }
  function leaveTalk() {
    if (!talking) return;
    clearTimeout(followTimer);
    talking = null;
    q = null;
    att = [];
    $("text").value = "";
    $("text").maxLength = 500;
    $("text").placeholder = "Message Claude";
    $("text").setAttribute("aria-label", "Message to Claude");
    $("stop").setAttribute("aria-label", "Stop Claude");
    $("back").setAttribute("aria-label", "All sessions");
    $("talk").hidden = $("talkBar").hidden = $("talkNote").hidden = $("talkRoom").hidden = true;
    $("reply").hidden = $("ro").hidden = true;
    $("talk").textContent = "";
    drawFiles();
  }
  // asks for the newest messages. all = also when nothing changed
  function seeTalk(all) {
    const t = talking;
    if (!t || t.seeing || !live()) return;
    t.seeing = true;
    local("open", { id: t.id, have: all ? undefined : t.ver }, m => {
      t.seeing = false;
      if (talking !== t) return;
      if (!t.id) return newDefaults(m);
      if (m.why === "lost" || m.why === "unsure") return;
      if (!m.ok) {
        t.gone = m.why;
        if (m.why !== "off" && t.items) t.items = null;
        return drawTalk();
      }
      t.gone = "";
      t.error = typeof m.error === "string" ? m.error : ""; // why the last answer failed after the question was taken
      if (m.same) {
        if ("live" in m) takeLive(m.live);
      } else {
        t.ver = String(m.ver || "");
        t.title = String(m.title || "Chat");
        t.web = !!m.web;
        t.thinking = String(m.thinking || "auto");
        t.model = m.model || null;
        takeChoices(m);
        t.own = !!m.instructions;
        t.used = +m.used || 0;
        t.context = +m.context || 0;
        t.long = !!m.compact; // there is something to compact
        t.summary = typeof m.summary === "string" ? m.summary : "";
        t.total = +m.total || 0;
        t.from = +m.from || 0;
        t.items = C.joinLocal(t.items || [], Array.isArray(m.items) ? m.items : []);
        $("title").textContent = t.title;
        takeLive(m.live);
        checkMaybe();
      }
      drawTalk();
      followTalk();
    });
  }
  // a computer that knows them says how new chats start; else the usual ones stay
  function newDefaults(m) {
    const t = talking;
    if (!m.ok) {
      if (m.why === "off") t.gone = "off";
      drawTalk();
      return checkMaybe();
    }
    t.web = !!m.web;
    t.thinking = String(m.thinking || "auto");
    t.model = m.model || null;
    takeChoices(m);
    drawTalk();
    checkMaybe();
  }
  // left undefined by a computer that does not know them: then they are not offered
  function takeChoices(m) {
    talking.longest = m.longest;
    talking.temperature = m.temperature;
  }
  function takeLive(l) {
    talking.live = l
      ? {
          text: String(l.text || ""),
          thought: String(l.thought || ""),
          read: l.read == null ? -1 : +l.read,
          run: l.run,
          compact: !!l.compact,
        }
      : null;
  }
  // the answer while it is written: only what is new, and nothing while nobody looks
  function followTalk() {
    clearTimeout(followTimer);
    const t = talking;
    if (!t || !t.id || !t.live || document.hidden || !live()) return;
    followTimer = setTimeout(() => {
      if (talking !== t || !t.live) return;
      const now = t.live;
      local("live", { id: t.id, text: now.text.length, thought: now.thought.length }, m => {
        if (talking !== t || t.live !== now) return;
        if (m.why === "lost") return;
        if (!m.ok && m.why !== "unsure") return seeTalk(true);
        if (m.ok && !m.live) {
          // the last words stay until the finished message is here
          $("say").textContent = now.compact ? "Done." : "The answer is complete.";
          return seeTalk(true);
        }
        // another answer began since the last look: its words do not belong behind these
        if (m.ok && m.live.run !== now.run) return seeTalk(true);
        if (m.ok) {
          now.text += String(m.live.text || "");
          now.thought += String(m.live.thought || "");
          now.read = m.live.read == null ? now.read : +m.live.read;
          if (m.context > 0 && !(t.model && t.model.service)) t.context = +m.context;
          drawTalk();
        }
        followTalk();
      });
    }, FOLLOW_MS);
  }
  // what the computer's own window changes is seen too
  function talkTick(n) {
    if (document.hidden) return;
    if (!$("chats").hidden && n % 5 === 0) askChats();
    if (talking && talking.id && !talking.live && n % 3 === 0) seeTalk(false);
    else if (talking && !talking.id && talking.maybe) checkMaybe();
  }
  function olderTalk() {
    const t = talking,
      first = t && t.items && t.items.length ? t.items[0].at : 0;
    if (!first || t.older) return;
    t.older = true;
    local("open", { id: t.id, before: first }, m => {
      if (talking !== t) return;
      setTimeout(() => (t.older = false), m.ok ? 0 : 3000);
      if (!m.ok) return m.why === "lost" ? undefined : status("Earlier messages could not be read. Try again.");
      if (!Array.isArray(m.items) || !t.items) return;
      keepPlace(() => {
        t.items = C.olderLocal(t.items, m.items);
        drawTalk();
      });
    });
  }
  const wholeKey = i => talking.id + ":" + i.at,
    wholeText = i => whole.get(wholeKey(i)) || String(i.text || "");
  function askWhole(i, then) {
    const t = talking,
      key = wholeKey(i);
    local("full", { id: t.id, at: i.at }, m => {
      if (talking !== t) return;
      if (!m.ok) return status(C.localSays(m.why));
      if (whole.size > 20) whole.clear();
      whole.set(key, String(m.text || ""));
      if (then) then();
      else keepPlace(drawTalk);
    });
  }
  const textButton = (t, name, fn) => {
    const b = el("button", "", t);
    b.type = "button";
    b.setAttribute("aria-label", name);
    b.onclick = () => fn(b);
    return b;
  };
  const labelNow = () => {
    const t = talking;
    if (t.model && t.model.service) return String(t.model.name || "");
    const l = known ? known.models : [],
      m = (t.model && l.find(x => x.id === t.model.name)) || l.find(x => x.now);
    return m ? String(m.label || "") : "";
  };
  function thoughtNode(x, open) {
    const d = el("details", "thought"),
      a = el("div", "ai");
    d.open = open;
    PT.draw(a, x, copy);
    d.append(el("summary", "", "Thoughts"), a);
    return d;
  }
  const searchedNode = words => el("p", "searched", "Searched for: " + String(words).slice(0, 400));
  // where the messages end that the model still reads
  function cutNode(summary) {
    if (!summary) return el("p", "said", "The model no longer sees the messages above.");
    const d = el("details", "thought"),
      a = el("div", "ai");
    PT.draw(a, summary, copy);
    d.append(el("summary", "", "The model reads a summary instead of the messages above"), a);
    return d;
  }
  function sourcesNode(l) {
    const d = el("div", "sources"),
      ol = el("ol");
    d.append(el("span", "", "Sources"), ol);
    for (const s of l) {
      const u = PT.url(String(s.url || "")),
        title = String(s.title || (u ? u.host : "Source")).slice(0, 200),
        li = el("li");
      li.append(u ? PT.link(title, u) : title);
      if (u) li.append(el("small", "", u.host + (s.via ? ", with the help of " + String(s.via).slice(0, 40) : ""))); // a title never hides where the link goes
      ol.append(li);
    }
    return d;
  }
  function questionNode(i, x, cut) {
    const e = el("div", "q"),
      a = el("div", "acts");
    for (const n of i.files || []) e.append(el("div", "fileName", "File: " + String(n)));
    if (x) e.append(PT.raw(el("div", "me"), x));
    if (cut) e.append(showAll(i));
    if (x) a.append(copyButton(i, cut, "Copy the question"));
    if (can) a.append(textButton("Change", "Change the question and ask again", () => change(i)));
    if (a.childElementCount) e.append(a);
    return e;
  }
  const showAll = i => {
    const b = textButton("Show all", "Show the whole text", () => askWhole(i));
    b.className = "earlier";
    return b;
  };
  const copyButton = (i, cut, name) =>
    textButton("Copy", name, b =>
      cut
        ? askWhole(i, () => {
            keepPlace(drawTalk);
            status("The whole text is here now. Tap Copy again.");
          })
        : copy(wholeText(i), b),
    );
  function answerNode(i, x, cut, last) {
    const e = el("div", ""),
      a = el("div", "acts"),
      body = el("div", "ai");
    if (i.thought) e.append(thoughtNode(String(i.thought), false));
    PT.draw(body, x, copy);
    e.append(body);
    if (cut) e.append(showAll(i));
    if (i.searched) e.append(searchedNode(i.searched));
    if (i.sources && i.sources.length) e.append(sourcesNode(i.sources));
    const end = C.localEnd(i.end);
    if (end) e.append(el("p", "note", end));
    if (x) a.append(copyButton(i, cut, "Copy the answer"));
    if (last && can) a.append(textButton("Answer again", "Answer again", again2));
    if (i.model) a.append(el("small", "", String(i.model).slice(0, 80)));
    e.append(a);
    return e;
  }
  function drawTalk() {
    const t = talking;
    if (!t) return;
    const box = $("talk"),
      old = t.nodes,
      f = [];
    t.nodes = new Map();
    // a message that did not change keeps its element: open thoughts stay open, selected text stays selected
    const node = (key, make) => {
      const n = old.get(key) || make();
      t.nodes.set(key, n);
      f.push(n);
    };
    if (chatsOn === false || t.gone === "off") node("off", offCard);
    else if (t.gone) node("gone" + t.gone, () => el("p", "empty", C.localSays(t.gone)));
    else if (!t.items) node("wait", () => el("p", "empty", "Loading…"));
    else {
      const l = t.items;
      if (l.length && l[0].at > 0)
        node("earlier", () => {
          const b = textButton("Show earlier messages", "Show earlier messages", olderTalk);
          b.className = "earlier";
          return b;
        });
      // a half answer in the chat is older than the live one; while the chat is made shorter the last answer is whole
      const shown = t.live && !t.live.compact && l.length && l[l.length - 1].role === "assistant" ? l.slice(0, -1) : l;
      for (const i of shown) {
        if (t.from && i.at === t.from) node("cut" + t.from + ":" + t.summary, () => cutNode(t.summary));
        const x = wholeText(i),
          cut = !!i.cut && !whole.has(wholeKey(i)),
          last = !t.live && !t.writes && i === shown[shown.length - 1];
        node(JSON.stringify([can, last, cut, x.length, i]), () =>
          i.role === "user" ? questionNode(i, x, cut) : answerNode(i, x, cut, last),
        );
      }
      if (t.writes && !t.live && t.writes.text)
        node("mine" + t.writes.text, () => {
          const e = PT.raw(el("div", "me"), t.writes.text);
          e.append(waitSign("Sending…"));
          return e;
        });
      if (t.live) f.push(liveNode(t));
      if (!f.length)
        node("new" + can, () => {
          const p = el(
            "p",
            "empty",
            can
              ? "Ask anything. The model runs on your computer, or at the service you chose."
              : C.localSays("not_allowed"),
          );
          return p;
        });
      const lastOne = shown[shown.length - 1];
      if (t.error && !t.live && !t.writes)
        node("error" + t.error, () => {
          const p = el("p", "failed", C.localSays(t.error));
          p.setAttribute("role", "alert");
          return p;
        });
      if (!t.live && !t.writes && can && lastOne && lastOne.role === "user")
        node("unanswered" + lastOne.at, () => {
          const e = el("div", "acts");
          e.append(textButton("Answer again", "Answer this question", again2));
          return e;
        });
    }
    box.replaceChildren(...f);
    drawBar();
    toEnd();
  }
  function liveNode(t) {
    const e = el("div", ""),
      l = t.live,
      open = !!(t.thoughtNode && t.thoughtNode.open);
    if (l.thought) {
      // the thoughts are complete long before the answer is
      if (t.thoughtDrawn !== l.thought) t.thoughtNode = thoughtNode(l.thought, open);
      t.thoughtDrawn = l.thought;
      e.append(t.thoughtNode);
    }
    if (l.text) {
      const a = el("div", "ai");
      PT.draw(a, l.text, copy);
      e.append(a);
    } else {
      const b = el("div", "busy");
      b.append(el("i"), el("i"), el("i"), l.compact ? C.localWait(-7) : l.thought ? "Thinking…" : C.localWait(l.read));
      b.setAttribute("role", "status");
      e.append(b);
    }
    return e;
  }
  // the bar above the box, the header and what may be done now
  function drawBar() {
    const t = talking;
    if (!t) return;
    const name = labelNow(),
      off = chatsOn === false || !!t.gone;
    $("sub").className = "";
    $("sub").textContent = off
      ? ""
      : [t.live ? (t.live.compact ? "compacting" : "answering") : "", name].filter(Boolean).join(" · ");
    if (t.live) $("sub").className = "working";
    $("talkModel").textContent = name || "Choose a model";
    $("talkModel").setAttribute("aria-label", name ? "Model: " + name + ". Choose another one" : "Choose a model");
    $("talkWeb").setAttribute("aria-pressed", String(t.web));
    $("talkWeb").textContent = t.web ? "Web search on" : "Web search";
    $("reply").hidden = off || !can;
    $("ro").hidden = off || can;
    $("ro").textContent = C.localSays("not_allowed");
    // the name of a model is long and stands right above
    $("text").placeholder = "Message";
    $("text").setAttribute("aria-label", name ? "Message to " + name : "Message to the model");
    $("stop").setAttribute("aria-label", t.live && t.live.compact ? "Stop compacting" : "Stop the answer");
    const room = C.localRoom(t.used, t.context);
    $("talkRoom").hidden = !room && !t.long;
    $("talkRoom").classList.toggle("full", !!room && room.full >= 80);
    $("roomBar").hidden = !room || !room.full;
    $("roomBar").style.setProperty("--full", (room ? room.full : 0) + "%");
    $("roomText").textContent = room ? room.text : "";
    $("compact").hidden = !t.long || !!t.live || !!t.writes || !!t.maybe;
    fit();
  }
  function fitTalk() {
    const t = talking,
      none = !$("text").value.trim() && !att.length,
      says = t.maybe
        ? "The connection broke while this went out. Looking whether it arrived…"
        : t.note ||
          (t.edit ? "You change an earlier question. The model answers it again." : C.localLinks($("text").value));
    $("stop").hidden = !t.live;
    $("send").hidden = !!t.live;
    $("send").disabled = none || !!t.writes || !!t.maybe;
    $("attach").hidden = !!t.edit;
    $("held").hidden = $("chips").hidden = true;
    $("talkNote").hidden = !says;
    $("talkNote").firstElementChild.textContent = says;
    $("talkDrop").hidden = !t.edit || !!t.maybe;
  }
  $("talkDrop").onclick = () => endEdit();
  function endEdit() {
    const t = talking;
    if (!t) return;
    t.edit = null;
    t.note = "";
    $("text").value = drafts.get(t.id) || "";
    fit();
  }
  function change(i) {
    const t = talking;
    if (t.live || t.writes || t.maybe) return status(C.localSays("busy"));
    const go = () => {
      const x = wholeText(i);
      if (C.bytes({ t: "local", op: "edit", n: 1e9, id: t.id, at: i.at, text: x }) > C.MOST_BYTES)
        return status("This question is too long to change on a phone. Change it in Chilli on your computer.");
      keepDraft();
      t.edit = { at: i.at };
      t.note = "";
      $("text").value = x;
      fit();
      $("text").focus();
    };
    if (i.cut && !whole.has(wholeKey(i))) askWhole(i, go);
    else go();
  }
  function sayTalk() {
    const t = talking,
      text = $("text").value.trim(),
      files = t.edit ? [] : ready();
    if (t.writes || t.maybe || !can || (!text && !att.length)) return;
    if (t.live) return status(C.localSays("busy"));
    if (!files) return status("Wait until every file has arrived, or remove it.");
    if (!live()) return status(C.localSays("lost"));
    if (t.edit && !text) return;
    const op = t.edit ? "edit" : "send",
      o = t.edit ? { id: t.id, at: t.edit.at, text } : { id: t.id, text, files, web: t.web };
    // counted in bytes: an emoji or a letter of another script takes up to four
    const over = C.bytes({ t: "local", op, n: 1e9, ...o }) - C.MOST_BYTES;
    if (over > 0) {
      t.note =
        "Too long to send from a phone: about " +
        Math.ceil((over / C.bytes(text)) * text.length) +
        " characters too many. Shorten it, or attach the text as a file.";
      return fit();
    }
    quiet();
    t.note = "";
    write(op, o);
  }
  function again2() {
    const t = talking;
    if (!t || t.live || t.writes || !can) return;
    write("again", { id: t.id });
  }
  $("compact").onclick = () => {
    const t = talking;
    if (!t || t.live || t.writes || t.maybe || !can) return;
    write("compact", { id: t.id });
  };
  const asks = op => op === "send" || op === "edit"; // the others carry no words that could get lost
  // One write at a time. What a broken line leaves open is looked up, never sent a second time by itself
  function write(op, o) {
    const t = talking,
      mine = {
        op,
        text: o.text || "",
        at: op === "edit" ? o.at : t.total || 0,
        chats: known ? known.chats.map(c => c.id) : [],
        listed: !!known && !$("chSearch").value.trim(),
      };
    t.writes = mine;
    t.error = "";
    stick = true;
    drawTalk();
    local(op, o, m => {
      t.writes = null;
      if (talking !== t) return;
      if (m.ok) return arrivedAt(m.id || t.id, mine);
      if (asks(op) && (m.why === "lost" || m.why === "unsure")) {
        t.maybe = mine;
        t.note = "";
        drawTalk();
        return checkMaybe();
      }
      t.note = C.localSays(m.why);
      drawTalk();
      if (m.why === "model") pickModel();
      seeTalk(true);
    });
  }
  function arrivedAt(id, mine) {
    const t = talking;
    t.maybe = null;
    t.note = "";
    if (asks(mine.op)) {
      // what was typed since then stays; a draft from before the change comes back
      const rest = $("text").value.trim() === mine.text ? "" : $("text").value,
        next = rest || (mine.op === "edit" ? drafts.get(t.id) || "" : "");
      drafts.delete(t.id);
      if (next) drafts.set(id, next);
      saveDrafts();
      $("text").value = next;
      t.edit = null;
      clearFiles();
    }
    if (id !== t.id) {
      // a new chat, or a copy that goes on from the changed question
      t.id = id;
      t.ver = undefined;
      if (mine.op === "edit") t.items = null;
      history.replaceState(history.state, "", "#c-" + id);
      askChats();
    }
    t.seeing = false;
    seeTalk(true);
    drawTalk();
  }
  // Did the question arrive before the line broke? The chat itself says it, or one that is new since then
  function checkMaybe() {
    const t = talking,
      p = t && t.maybe;
    if (!p || t.looking || !live()) return;
    t.looking = true;
    const ended = (id, sure) => {
      t.looking = false;
      if (talking !== t || t.maybe !== p) return;
      if (id) return arrivedAt(id, p);
      if (!sure) return; // the next round looks again
      t.maybe = null;
      t.note =
        p.listed || t.id
          ? "It did not arrive. You can send it again."
          : "It may have gone out: look at your chats before you send it again.";
      drawTalk();
    };
    const look = (id, at, no) =>
      local("open", { id }, m => {
        if (m.why === "lost" || m.why === "unsure") return ended("", false);
        if (m.ok && Array.isArray(m.items) && C.holdsQuestion(m.items, p.text, at)) return ended(id, true);
        no();
      });
    const others = () =>
      local("list", {}, m => {
        if (!m.ok) return ended("", m.why !== "lost" && m.why !== "unsure");
        if (!p.listed) return ended("", true);
        const fresh = (m.chats || [])
          .map(c => String(c.id))
          .filter(id => !p.chats.includes(id))
          .slice(0, 3);
        const next = () => (fresh.length ? look(fresh.shift(), 0, next) : ended("", true));
        next();
      });
    if (t.id) look(t.id, p.at, p.op === "edit" ? others : () => ended("", true));
    else others();
  }
  function stopTalk() {
    const t = talking;
    if (!t.live) return;
    status("Stopping…");
    local("stop", { id: t.id }, m => {
      status(m.ok ? "" : C.localSays(m.why));
      if (talking === t) seeTalk(true);
    });
  }

  /* settings of the open chat */
  function setTalk(o, then) {
    const t = talking;
    local("set", { id: t.id, ...o }, m => {
      if (!m.ok) status(C.localSays(m.why));
      if (talking !== t) return;
      if (m.ok) Object.assign(t, o);
      drawBar();
      if (then) then();
    });
  }
  $("talkWeb").onclick = () => {
    const t = talking;
    if (!t.web && known && !known.web) return status(C.localSays("webset"));
    // a new chat takes it along with its first question; the usual setting for new chats stays
    if (!t.id) {
      t.web = !t.web;
      return drawBar();
    }
    setTalk({ web: !t.web });
  };
  $("talkModel").onclick = pickModel;
  function pickModel() {
    const t = talking,
      B = sheet("Model");
    const draw = () => {
      B.textContent = "";
      const now = labelNow(),
        service = (t.model && t.model.service) || "";
      const row = (label, sv, name) => {
        const on = service === sv && label === now,
          b = sheetButton(B, label, on ? "Answers now" : "", () => {
            shut();
            if (on) return;
            status("Switching the model…");
            local("model", { id: t.id, service: sv, name }, m => {
              status(m.ok ? "" : C.localSays(m.why));
              if (talking !== t || !m.ok) return;
              t.model = { service: sv, name };
              t.note = "";
              drawBar();
              askChats();
              if (t.id) seeTalk(true);
            });
          });
        b.setAttribute("aria-pressed", String(on));
      };
      const k = known || { models: [], services: [] };
      if (k.models.length) B.append(el("h3", "", "On your computer"));
      for (const m of k.models) row(String(m.label || "Model"), "", String(m.id));
      for (const s of k.services) {
        B.append(el("h3", "", String(s.name || "Service") + ": your text goes to this service"));
        for (const n of s.models || []) row(String(n), String(s.id), String(n));
      }
      if (!k.models.length && !k.services.length)
        B.append(
          el(
            "p",
            "note",
            known ? "There is no model yet. Get one in Chilli on your computer: Home > Local models." : "Loading…",
          ),
        );
    };
    draw();
    $("sheetX").focus({ preventScroll: true });
    askChats(() => {
      if (
        talking === t &&
        !$("sheet").hidden &&
        $("sheetT").textContent === "Model" &&
        !B.contains(document.activeElement)
      )
        draw();
    });
  }
  function moreTalk() {
    const t = talking,
      B = sheet(t.title);
    if (chatsOn !== false && !t.gone) {
      if (can) {
        const choose = (what, key, list) => {
          const title = t.id ? what : what + " in new chats";
          sheetButton(B, title, C.choiceName(list, t[key]), () => {
            const S = sheet(title);
            if (key === "thinking") S.append(el("p", "note", "For models that can think before they answer."));
            for (const [v, name, note] of list) {
              const b = sheetButton(S, name, note, () => {
                shut();
                setTalk({ [key]: v });
              });
              b.setAttribute("aria-pressed", String(v === t[key]));
            }
            $("sheetX").focus({ preventScroll: true });
          });
        };
        choose("Thinking", "thinking", C.THINKING);
        if (t.longest !== undefined) choose("Answer length", "longest", C.LONGEST);
        if (t.temperature !== undefined) choose("Creativity", "temperature", C.MOODS);
      }
      if (t.id) {
        if (can) manage(B, t.id, t.title);
        const url = location.origin + "/#c-" + t.id;
        if (navigator.share)
          sheetButton(B, "Share link to this chat", "Opens only on a connected phone, with your password", () => {
            shut();
            navigator.share({ title: t.title, url }).catch(() => {});
          });
        sheetButton(
          B,
          "Copy link to this chat",
          navigator.share ? "" : "Opens only on a connected phone, with your password",
          () => {
            shut();
            copy(url);
          },
        );
        if (t.items && t.items.length)
          sheetButton(B, "Copy the messages shown here", "", () => {
            shut();
            copy(t.items.map(i => (i.role === "user" ? "You: " : "Model: ") + wholeText(i)).join("\n\n"));
          });
      }
      if (t.own)
        B.append(el("p", "note", "This chat has its own instructions. You see and change them on your computer."));
    }
    from = $("more");
    $("sheetX").focus({ preventScroll: true });
  }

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
    forgetTalks();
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
    forgetTalks();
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
