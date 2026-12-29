/* Words and rules of the phone page that need no page: the shell, the history list, the session list and the connection.
   tests/test-phone-shell.js */
(function (root) {
  "use strict";
  /* ---- plain shells ---- */
  // "on": commands can be typed; "off": a shell, but the switch on the computer is off; "": not a plain shell
  const shellKind = sh => (!sh || (sh.state !== "prompt" && sh.state !== "program") ? "" : sh.on ? "on" : "off");
  const OFF = "To type commands here, turn on “Type commands in shells” in Chilli's phone settings on your computer.";
  // what the phone saw in front: a command meant for the prompt must not land in a program
  const expect = sh => (sh && sh.state === "program" ? String(sh.name) : "");
  const KEYS = [
    ["esc", "Esc", "Escape"],
    ["tab", "Tab", "Tab"],
    ["ctrl-c", "^C", "Control C, stop"],
    ["up", "↑", "Arrow up"],
    ["down", "↓", "Arrow down"],
    ["left", "←", "Arrow left"],
    ["right", "→", "Arrow right"],
    ["enter", "Enter", "Enter"],
    ["ctrl-r", "^R", "Control R, search history"],
    ["ctrl-l", "^L", "Control L, clear the screen"],
    ["ctrl-d", "^D", "Control D, end of input"],
  ];
  const SAYS = {
    off: OFF,
    changed: "What runs in the shell changed, so nothing was sent. Look, then send again.",
    agent: "An agent runs here now, so nothing was sent.",
    session: "This session is not open in Chilli any more.",
    unknown: "Chilli cannot tell what runs here, so nothing was sent.",
    draft: "Text may already stand in this shell's line. Look at it, then press Enter or ^C first.",
    bad: "This cannot be sent: it holds characters a command cannot have, or is too long.",
    many: "Confirm the lines before they run.",
    fast: "Too fast. Wait a moment.",
    late: "Too late: nothing was sent. Try again.",
    replay: "This was sent already, so nothing more was sent.",
    not_allowed: "This phone may not type any more.",
    unsure: "Your computer did not answer in time. It may have run: look before you send it again.",
    no: "The history cannot be read right now.",
  };
  const says = res => SAYS[res] || "Nothing was sent.";
  const lines = text => String(text).replace(/\r\n?/g, "\n").replace(/\n+$/, "").split("\n");
  // icons of styled prompts, for a phone that could not load the symbols font
  const stripIcons = s => String(s).replace(/[\ue000-\uf8ff]|[\udb80-\udbff][\udc00-\udfff]/g, "");
  const remember = (list, cmd) => [cmd, ...list.filter(x => x !== cmd)].slice(0, 100);
  // newest first: what this phone sent, then the shell's own file; search finds parts of a command
  function history(mine, theirs, search) {
    const want = String(search || "").toLowerCase(),
      seen = new Set();
    return [...mine, ...theirs]
      .map(String)
      .filter(c => !seen.has(c) && seen.add(c) && c.toLowerCase().includes(want))
      .slice(0, 200);
  }
  /* ---- header and list ---- */
  const running = sh => (sh && sh.state === "program" ? sh.name + " is running" : "");
  const header = (s, state, cwd) =>
    [running(s.shell) || state || "ready", s.model ? "local model: " + s.model : "", s.shell ? cwd : ""]
      .filter(Boolean)
      .join(" · ");
  const waited = secs =>
    !secs
      ? ""
      : secs < 60
        ? "waiting under 1 min"
        : secs < 3600
          ? "waiting " + Math.floor(secs / 60) + " min"
          : "waiting " + Math.floor(secs / 3600) + " h";
  // the one that waits longest, other than the session on screen
  const nextNeed = (list, cur) =>
    list.filter(s => s.id !== cur && s.state === "needs you").sort((a, b) => (b.waited || 0) - (a.waited || 0))[0] ||
    null;
  const otherAgent = a => !!a && a !== "claude";
  /* ---- connection ---- */
  const AWAY = "Your computer does not answer. It may be asleep or offline, or phone access is off.";
  // is this my message, with whatever files stand behind it?
  const flat = x => String(x).replace(/\s+/g, " ").trim();
  const same = (i, text, clean) => flat(clean(String(i.x || ""))).split(" File: ")[0] === flat(text);
  // is it the newest of my own that Claude has? One that still waits counts: it did reach the computer
  function newestIs(items, text, clean) {
    const mine = items.filter(i => i.k === "me").pop();
    return !!mine && !!text && same(mine, text, clean);
  }
  const countMine = (items, text, clean) => items.filter(i => i.k === "me" && same(i, text, clean)).length;
  /* ---- the chat, block by block. Every item says where it stands (a) in the computer's record ---- */
  const KEEP = 300;
  // the newest block takes the place of the end of what is held; older items stay, unless there is a gap between
  function joinNewest(held, heldFrom, items, from) {
    const real = held.filter(i => !i.w),
      last = real.length ? real[real.length - 1].a : undefined;
    if (last === undefined || !items.length || items[0].a === undefined || !items.some(i => i.a <= last))
      return { items, from };
    const kept = real.filter(i => i.a < items[0].a),
      all = kept.concat(items);
    let cut = Math.max(0, all.length - Math.max(KEEP, items.length));
    while (cut && cut < all.length && all[cut].a === all[cut - 1].a) cut++;
    return { items: all.slice(cut), from: cut ? all[cut].a : kept.length ? heldFrom : from };
  }
  // an older block goes in front; too many then: the newest end is let go (detached from what is live)
  function joinOlder(held, heldFrom, items) {
    const all = items.filter(i => i.a < heldFrom).concat(held);
    let end = Math.min(all.length, Math.max(KEEP, items.length));
    while (end < all.length && all[end].a === all[end - 1].a) end++;
    return { items: all.slice(0, end), detached: end < all.length };
  }
  /* ---- chats with the models of the computer (message "local") ---- */
  const LOCAL = {
    off: "Chats are switched off for phones. On your computer open Chilli, go to Settings > Phone and turn on “Chats with models on this computer”.",
    not_allowed: "This phone may only read. To write, allow answers for this phone in Chilli: Settings > Phone.",
    gone: "This chat is not there any more. Go back and choose another one.",
    busy: "Another answer is being written on your computer. Wait for it, or stop it.",
    loading: "The model is still loading. Wait a moment, then send again.",
    model: "No model is chosen. Tap the name of the model and choose one.",
    engine: "The model could not be started. Open Models in Chilli on your computer.",
    long: "This chat is longer than the model can hold. Start a new chat, or choose a larger context size on your computer.",
    full: "This chat is full. Start a new one.",
    disk: "The chat could not be saved. Check that your computer has free space.",
    files:
      "The files cannot go along: they are too long together, or one is gone from your computer. Remove them and attach fewer.",
    nottext: "A file is of a kind that cannot be read. Text, CSV, PDF, Word, Excel and PowerPoint files work.",
    large: "A file is too large. A file may have up to 15 MB.",
    olddoc:
      "A file is from an old version of Office, or has a password. Save it as .docx, .xlsx or .pptx and attach it again.",
    locked: "A PDF is protected. Save a copy without the protection, then attach that.",
    scan: "A PDF has no text, only pictures of pages. Use a copy with text recognition (OCR).",
    notext: "There is no text in a file. Remove it and send again.",
    broken: "A file is damaged or too complex to read. Open it in its own program and save it again.",
    slow: "Reading the files takes too long. Attach fewer or smaller ones, or attach them in Chilli on your computer.",
    short: "There is nothing to compact yet: the model keeps the last question and its answer.",
    nosummary: "The model wrote no summary. The chat is as it was. Try again, or choose another model.",
    message: "This message is too long. Send it in smaller parts.",
    svcgone: "The service of this chat was deleted. Choose another model.",
    svcanswer: "The service did not give a usable answer. Try again, or choose another model.",
    inuse: "Sessions on your computer use another model right now. Close them first, or choose the model they use.",
    late: "Too late: nothing was sent. Try again.",
    unsure: "Your computer did not answer in time. It may have worked: look before you try again.",
    lost: "There is no connection to your computer. Try again when it is back.",
    chats: "You have 500 chats. Delete some you do not need, then try again.",
    webset: "Set up web search in Chilli on your computer first, or turn the search off.",
    weblimit: "The search service says your limit is reached. Turn off the search, or try again later.",
    webfree: "The free search has no answer now. Try again later, or turn off the search.",
    webconnect: "Your computer has no connection to the search service. Turn off the search, or try again later.",
    svckey: "The service refused your key. Check it in Chilli on your computer.",
    svclimit: "The service says a limit is reached, or there is no credit left. Try again later.",
    svcconnect: "Your computer has no connection to the service. Check its network.",
    svcslow: "The service did not answer in time. Try again.",
  };
  const has = (o, k) => Object.prototype.hasOwnProperty.call(o, k);
  const localSays = why =>
    has(LOCAL, why) ? LOCAL[why] : "That did not work. Try again, or look at the chat in Chilli on your computer.";
  // the numbers of app/ChatHost.cs, in the words of the computer's page
  const localWait = read =>
    read === -2
      ? "Searching the web…"
      : read === -5
        ? "Choosing the search words…"
        : read === -6
          ? "Reading the best pages…"
          : read === -4
            ? "Reading the page…"
            : read === -7
              ? "Making the chat shorter…"
              : read === -3
                ? "Waiting for the service…"
                : read < 0
                  ? "Loading the model…"
                  : read < 100
                    ? "Reading the chat… " + Math.round(read) + "%"
                    : "Thinking…";
  // said before a question goes out: the computer opens what stands in it
  const localLinks = text =>
    /https:\/\/[^\s<>"'`\\]/i.test(text)
      ? "Your computer opens the links for the model. A page it cannot read is read by Jina AI (r.jina.ai), which then gets the address."
      : "";
  const LOCAL_ENDS = {
    length: "Stopped at the longest answer you set.",
    full: "No room left in the context. Start a new chat, or choose a larger context size on your computer.",
    limit: "Stopped: this chat is as large as Chilli can save. Start a new one.",
    cut: "Not finished.",
  };
  const localEnd = end => (has(LOCAL_ENDS, end) ? LOCAL_ENDS[end] : "");
  const THINKING = [
    ["auto", "As the model likes"],
    ["on", "On"],
    ["short", "Short"],
    ["off", "Off"],
  ];
  // the choices of the computer's page: what is saved, its name, what it means
  const LONGEST = [
    [0, "No limit", "The model stops when it is done"],
    [512, "Short", "Stops after about 350 words"],
    [2048, "Medium", "Stops after about 1,500 words"],
    [8192, "Long", "Stops after about 6,000 words"],
  ];
  const MOODS = [
    [null, "Model's own", "As its maker suggests"],
    [0.2, "Exact", "For facts, numbers and code"],
    [0.7, "Balanced", "For most questions"],
    [1.1, "Creative", "For stories and ideas"],
  ];
  // the computer can choose values that have no name here
  const choiceName = (list, value) => {
    const x = list.find(x => x[0] === value);
    return x ? x[1] : list === LONGEST ? value + " tokens" : String(value);
  };
  // how full the context is after the last answer. null = nothing to say yet; context 0 = the size is not known
  function localRoom(used, context) {
    if (!(used > 0)) return null;
    const count = n => (n < 1000 ? String(n) : (n / 1000).toFixed(n < 100000 ? 1 : 0) + "k"),
      full = context > 0 ? Math.min(100, Math.round((used / context) * 100)) : 0;
    return {
      full,
      text: context > 0 ? `Context: ${count(used)} of ${count(context)} (${full}%)` : `Context: ${count(used)} tokens`,
    };
  }
  const DAY = 86400000;
  function groupOf(changed, now) {
    const today = new Date(now).setHours(0, 0, 0, 0);
    return changed >= today
      ? "Today"
      : changed >= today - DAY
        ? "Yesterday"
        : changed >= today - 7 * DAY
          ? "Last 7 days"
          : "Older";
  }
  // the computer takes 8192 bytes in one message; the rest is for the seal around it
  const MOST_BYTES = 8000,
    bytes = o => new TextEncoder().encode(JSON.stringify(o)).length;
  // what PhoneFiles.cs takes and DocText.cs can read
  const CHAT_FILE =
    /\.(pdf|docx|xlsx|pptx|odt|ods|odp|epub|rtf|tsv|txt|md|csv|json|log|xml|ya?ml|toml|html|css|jsx?|tsx?|py|cs|java|kt|swift|go|rs|rb|php|sql|c|h|cpp)$/i;
  // the newest messages take the place of the end of what is held. A gap or a shorter chat: older ones are let go
  function joinLocal(held, items) {
    if (!items.length) return [];
    const first = items[0].at,
      kept = held.filter(i => i.at < first);
    return first === 0 || (kept.length && kept[kept.length - 1].at === first - 1) ? kept.concat(items) : items;
  }
  const olderLocal = (held, items) => (held.length ? items.filter(i => i.at < held[0].at).concat(held) : items);
  // did this question reach the chat? at: the first place where it can stand
  const holdsQuestion = (items, text, at) =>
    items.some(i => i.role === "user" && i.at >= at && flat(i.text) === flat(text));
  const C = {
    localSays,
    localWait,
    localLinks,
    localEnd,
    THINKING,
    LONGEST,
    MOODS,
    choiceName,
    localRoom,
    groupOf,
    MOST_BYTES,
    bytes,
    CHAT_FILE,
    joinLocal,
    olderLocal,
    holdsQuestion,
    KEEP,
    joinNewest,
    joinOlder,
    shellKind,
    OFF,
    expect,
    KEYS,
    says,
    lines,
    stripIcons,
    remember,
    history,
    running,
    header,
    waited,
    nextNeed,
    otherAgent,
    AWAY,
    newestIs,
    countMine,
  };
  if (typeof module === "object" && module.exports) module.exports = C;
  else root.PhoneCore = C;
})(typeof self !== "undefined" ? self : this);
