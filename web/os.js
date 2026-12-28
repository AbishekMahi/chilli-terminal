// The one place that knows which system Chilli runs on. The program sets window.CHILLI_OS = "mac" before any script runs; without it
// (Windows) every function here gives back what it was given. Loaded first, in <head>. Tests switch with require("./os.js").set("mac").
(function (root) {
  "use strict";
  let mac = root.CHILLI_OS === "mac";

  // action: [default on Windows, default on a Mac], "" = none on a Mac. Never Ctrl+letter on a Mac: it belongs to the shell. Cmd+Q, Cmd+H
  // and Cmd+M belong to the menu bar.
  const KEYS = {
    newTab: ["ctrl+shift+t", "cmd+t"],
    newClaudeTab: ["ctrl+shift+l", "cmd+shift+l"],
    closeTab: ["ctrl+shift+w", "cmd+w"],
    nextTab: ["ctrl+tab", "ctrl+tab"],
    prevTab: ["ctrl+shift+tab", "ctrl+shift+tab"],
    palette: ["ctrl+shift+p", "cmd+shift+p"],
    quickOpen: ["ctrl+p", "cmd+p"],
    find: ["ctrl+shift+f", "cmd+f"],
    copy: ["ctrl+shift+c", "cmd+c"],
    paste: ["ctrl+shift+v", "cmd+v"],
    richInput: ["ctrl+g", "cmd+g"],
    toggleSidebar: ["ctrl+b", "cmd+b"],
    toggleExplorer: ["ctrl+shift+e", "cmd+shift+e"],
    zoomIn: ["ctrl+=", "cmd+="],
    zoomOut: ["ctrl+-", "cmd+-"],
    zoomReset: ["ctrl+0", "cmd+0"],
    settings: ["ctrl+,", "cmd+,"],
    zen: ["ctrl+\\", "cmd+\\"],
    nextAsking: ["ctrl+shift+j", "cmd+shift+j"],
    notes: ["ctrl+shift+n", "cmd+shift+n"],
    needsYou: ["ctrl+shift+y", "cmd+shift+y"],
    activity: ["ctrl+shift+a", "cmd+shift+a"],
    preview: ["ctrl+shift+u", "cmd+shift+u"],
    previewMax: ["ctrl+shift+m", "cmd+shift+m"],
    previewPick: ["ctrl+shift+k", "cmd+shift+k"],
    help: ["f1", "cmd+?"],
    splitRight: ["ctrl+shift+d", "cmd+d"],
    splitDown: ["ctrl+shift+o", "cmd+shift+d"],
    paneZoom: ["ctrl+shift+z", "cmd+shift+enter"],
    paneFocusLeft: ["alt+shift+arrowleft", "cmd+alt+arrowleft"],
    paneFocusRight: ["alt+shift+arrowright", "cmd+alt+arrowright"],
    paneFocusUp: ["alt+shift+arrowup", "cmd+alt+arrowup"],
    paneFocusDown: ["alt+shift+arrowdown", "cmd+alt+arrowdown"],
    paneFocusLeftAlt: ["ctrl+alt+arrowleft", ""],
    paneFocusRightAlt: ["ctrl+alt+arrowright", ""],
    paneFocusUpAlt: ["ctrl+alt+arrowup", ""],
    paneFocusDownAlt: ["ctrl+alt+arrowdown", ""],
    paneResizeLeft: ["ctrl+alt+shift+arrowleft", "cmd+ctrl+arrowleft"],
    paneResizeRight: ["ctrl+alt+shift+arrowright", "cmd+ctrl+arrowright"],
    paneResizeUp: ["ctrl+alt+shift+arrowup", "cmd+ctrl+arrowup"],
    paneResizeDown: ["ctrl+alt+shift+arrowdown", "cmd+ctrl+arrowdown"],
  };
  // shortcuts that are still the Windows defaults get the Mac ones, those the user chose stay
  function fixKeys(...maps) {
    if (mac)
      for (const m of maps)
        if (m)
          for (const a in m) {
            const k = KEYS[a];
            if (!k || String(m[a]).toLowerCase() !== k[0]) continue;
            if (k[1]) m[a] = k[1];
            else delete m[a];
          }
  }
  const MODS = ["cmd", "ctrl", "alt", "shift"],
    ALIAS = { command: "cmd", meta: "cmd", option: "alt", opt: "alt", control: "ctrl" };
  const parts = k => {
    k = String(k || "").toLowerCase();
    const plus = k === "+" || k.endsWith("++");
    const p = (plus ? k.slice(0, -1) : k)
      .split("+")
      .filter(Boolean)
      .map(x => ALIAS[x] || x);
    if (plus) p.push("+");
    return p;
  };
  // one spelling for each shortcut, whatever the order in config.json
  function norm(k) {
    if (!mac) return k.toLowerCase();
    const p = parts(k);
    return [...MODS.filter(m => p.includes(m)), ...p.filter(x => !MODS.includes(x))].join("+");
  }
  // with Shift the key itself is another one ("=" is "+"), and Cmd+Shift+] is a habit for the next tab
  function moreKeys(map, keys) {
    if (!mac) return;
    const add = (a, def, l) => {
      if (keys[a] === def) for (const k of l) if (!map[k]) map[k] = a;
    };
    add("zoomIn", "cmd+=", ["cmd++", "cmd+shift++", "cmd+shift+="]);
    add("zoomOut", "cmd+-", ["cmd+_", "cmd+shift+_"]);
    add("help", "cmd+?", ["cmd+shift+?", "cmd+shift+/", "f1"]);
    add("nextTab", "ctrl+tab", ["cmd+shift+]", "cmd+shift+}"]);
    add("prevTab", "ctrl+shift+tab", ["cmd+shift+[", "cmd+shift+{"]);
  }
  // the key for commands inside a text field or panel (save, send, find)
  const mod = e => (mac ? !!e.metaKey && !e.ctrlKey : e.ctrlKey);
  // Copy and Paste of the menu bar, also ⌘C and ⌘V that no script took. true: the text field that has the keyboard, or the
  // selected text of the page, does it itself. false: the terminal does (run).
  function nativeEdit(op, doc) {
    const a = doc.activeElement;
    if (a && a.closest && a.closest(".term")) return false;
    if (a && (a.isContentEditable || /^(?:INPUT|TEXTAREA)$/.test(a.tagName))) return true;
    return op === "copy" && String(doc.getSelection() || "") !== "";
  }
  // What a Mac user expects in a terminal: start and end of the line, words, clear, select all. term.input is the terminal's own way in,
  // so text the user typed but did not send stays known (ui-agent.js).
  const type = s => t => t.input(s, true);
  const TERM = {
    "cmd+arrowleft": type("\x01"),
    "cmd+arrowright": type("\x05"),
    "cmd+backspace": type("\x15"),
    "alt+arrowleft": type("\x1bb"),
    "alt+arrowright": type("\x1bf"),
    "alt+backspace": type("\x1b\x7f"),
    "cmd+k": t => t.clear(),
    "cmd+a": t => t.selectAll(),
  };
  const termKey = c => (mac && TERM[c]) || null;
  const SYM = { ctrl: "⌃", alt: "⌥", shift: "⇧", cmd: "⌘" },
    NAMES = {
      arrowleft: "←",
      arrowright: "→",
      arrowup: "↑",
      arrowdown: "↓",
      left: "←",
      right: "→",
      up: "↑",
      down: "↓",
      enter: "↩",
      tab: "⇥",
      backspace: "⌫",
      escape: "Esc",
      space: "Space",
    };
  function keyText(k) {
    const p = parts(k);
    return (
      ["ctrl", "alt", "shift", "cmd"]
        .filter(m => p.includes(m))
        .map(m => SYM[m])
        .join("") +
      p
        .filter(x => !MODS.includes(x))
        .map(x => NAMES[x] || x[0].toUpperCase() + x.slice(1))
        .join("")
    );
  }

  // whole texts that need other words on a Mac; a test checks that each one still exists in the page
  const TEXT = {
    " (Claude ran it with bash; this shell may be PowerShell)":
      " (Claude ran it with bash; this shell may be another one)",
    "Only local drive paths are opened (not network or device paths): ":
      "Only paths on this Mac are opened (not network or device paths): ",
    "https://git-scm.com/downloads/win": "https://git-scm.com/downloads/mac",
    "Only plain files on a local drive can be edited": "Only plain files on this Mac can be edited",
    "Type a full path on a local drive, like C:\\work\\notes.txt or C:\\work":
      "Type a full path, like /Users/you/work/notes.txt or ~/work",
    'Also: the ? button in the title bar, "Help: features" in the command palette, or Chilli.exe --action help:<topic>.':
      'Also: the ? button in the title bar, or "Help: features" in the command palette.',
    "an --add-dir folder must be a full local path such as C:\\work (no \\\\server, no relative path)":
      "an --add-dir folder must be a full path such as /Users/you/work (no network folder, no relative path)",
    "an --add-dir folder cannot use a device name (CON, NUL, COM1 ...) or end a part with a dot or space":
      "an --add-dir folder cannot be a device (/dev)",
    "PowerShell, no agent": "Your own shell, no agent",
    "it calls Windows functions directly": "it calls system functions directly",
    "Give at least one folder on a local disk (C:\\...)": "Give at least one full folder path (/Users/...)",
    "Auto-reload needs a session folder on a local drive": "Auto-reload needs a session folder on this Mac",
    "only local files (file:///C:/...)": "only local files (file:///Users/...)",
    "only local drive files": "only files on this Mac",
    " features are described in this panel; the same list is in docs\\FEATURES.md.":
      " features are described in this panel; the same list is in docs/FEATURES.md.",
  };
  const RULES = [
    [/\bWindows Explorer\b/g, "Finder"],
    [/\bin Explorer\b/g, "in Finder"],
    [/^Windows (?:pop-up|alert)\b/, "Notification"],
    [/\ba Windows (?:pop-up|message)\b/g, "a notification"],
    [/\bA Windows message\b/g, "A notification"],
    [/\bone Windows message\b/g, "one notification"],
    [/\bWindows Settings\b/g, "System Settings"],
    [/\bWindows (?:account|user)\b/g, "Mac user account"],
    [/\bWindows power settings\b/g, "energy settings"],
    [/\bWindows refused\b/g, "macOS refused"],
    [/\bWindows does not go to sleep\b/g, m => "your Mac does not go to sleep"],
    [/\bso Windows will\b/g, "so your Mac will"],
    [/\bterminal for Windows\b/g, "terminal for Mac"],
    [/\bWebView2 engine\b/g, "browser engine"],
    [/\bPowerShell profile\b/g, "shell profile"],
    [/\bPC\b/g, "Mac"],
    [
      /%(?:LOCAL)?APPDATA%\\Chilli((?:\\[\w.*-]*\w)*)/g,
      (m, p) => "~/Library/Application Support/Chilli" + p.replace(/\\/g, "/"),
    ],
    [/\bC:\\([\w.\\ -]*)/g, (m, p) => "/Users/you/" + p.replace(/\\/g, "/")],
    [
      /\b((?:(?:Ctrl|Alt|Shift)\+)+)(click|wheel)\b/g,
      (m, a, b) => a.replace(/Ctrl/, "Cmd").replace(/Alt/, "Option") + b,
    ],
    [
      /\b((?:(?:Ctrl|Alt|Shift)\+)+)(Enter|Tab|Left|Right|Up|Down|F\d{1,2}|[A-Z0-9](?![A-Za-z]))/g,
      (m, a, b) => keyText(a.toLowerCase().replace("ctrl", b === "Tab" ? "ctrl" : "cmd") + b.toLowerCase()),
    ],
    [/\bCtrl ([A-Z0-9+-])(?![A-Za-z])/g, "⌘$1"],
  ];
  function text(s) {
    if (!mac || typeof s !== "string") return s;
    if (Object.prototype.hasOwnProperty.call(TEXT, s)) return TEXT[s];
    for (const [r, w] of RULES) s = s.replace(r, w);
    return s[0] === "y" && s.startsWith("your Mac does") ? "Y" + s.slice(1) : s;
  }
  // the fixed texts of index.html, once, before anything else is in the page
  function page() {
    if (!mac || !root.document) return;
    const w = document.createTreeWalker(document.body, NodeFilter.SHOW_ELEMENT | NodeFilter.SHOW_TEXT);
    let n;
    while ((n = w.nextNode())) {
      if (n.nodeType === 3) {
        if (n.parentElement && /^(?:SCRIPT|STYLE)$/.test(n.parentElement.tagName)) continue;
        const t = text(n.data);
        if (t !== n.data) n.data = t;
        continue;
      }
      for (const a of ["title", "placeholder", "aria-label"])
        if (n.hasAttribute(a)) {
          const v = n.getAttribute(a),
            t = text(v);
          if (t !== v) n.setAttribute(a, t);
        }
    }
  }

  // "src/app", as git and links write it, for this system
  const native = p => (mac ? p : p.replace(/\//g, "\\"));
  const slashEnd = p => p.replace(mac ? /\/+$/ : /\\+$/, "");
  // A path typed into a session. Windows: "..." around one with a space. Mac: a backslash before everything a shell could read as more
  // than a letter, as Terminal does (the same rule as Os.ShellPath in app/Os.cs).
  const quote = p =>
    mac ? p.replace(/[^A-Za-z0-9_@%+=:,.\/~\u0080-\uffff-]/g, "\\$&") : p.includes(" ") ? '"' + p + '"' : p;

  const Os = {
    get mac() {
      return mac;
    },
    set(o) {
      mac = o === "mac";
    },
    KEYS,
    TEXT,
    fixKeys,
    norm,
    moreKeys,
    mod,
    nativeEdit,
    termKey,
    keyText,
    text,
    page,
    native,
    slashEnd,
    quote,
  };
  if (typeof module !== "undefined" && module.exports) {
    module.exports = Os;
    return;
  }
  root.Os = Os;
  root.osT = text;
  if (!mac || !root.document) return;

  document.documentElement.classList.add("mac"); // chilli.css leaves room for the three window buttons
  const host = root.chrome && root.chrome.webview;
  // no window buttons in full screen
  if (host)
    host.addEventListener("message", e => {
      if (typeof e.data !== "string" || !e.data.startsWith('{"t":"win"')) return;
      try {
        document.documentElement.classList.toggle("full", JSON.parse(e.data).full === true);
      } catch (x) {
        // not for us
      }
    });
  // WebKit lets a page copy only right after a click or key; the program always can
  if (host && navigator.clipboard)
    try {
      navigator.clipboard.writeText = t => {
        host.postMessage("J" + JSON.stringify({ t: "copy", text: String(t) }));
        return Promise.resolve();
      };
    } catch (e) {
      // the browser's own way stays
    }
  // Copy and Paste of the menu bar arrive as events. In a terminal they go the same way as the shortcuts, with the check before pasting.
  // Anywhere else the text field handles them.
  const inTerm = e => e.target && e.target.closest && e.target.closest(".term");
  document.addEventListener(
    "paste",
    e => {
      if (inTerm(e)) {
        e.preventDefault();
        e.stopImmediatePropagation();
        root.run("paste");
      }
    },
    true,
  );
  document.addEventListener(
    "copy",
    e => {
      if (inTerm(e)) {
        e.preventDefault();
        e.stopImmediatePropagation();
        root.run("copy");
      }
    },
    true,
  );
})(typeof window !== "undefined" ? window : globalThis);
