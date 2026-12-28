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
  const C = {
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
