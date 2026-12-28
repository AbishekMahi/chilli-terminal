// The in-app help on a Mac: the entries of help-data.js with Mac words. Loaded after it, on a Mac only (help-boot.js).
// Most texts only need the general wording rules of os.js; SAY holds the ones that say something else on a Mac.
// tests/test-os.js fails when a text here is no longer in help-data.js, or when a Windows word is left over.
(function (root) {
  "use strict";
  const node = typeof module !== "undefined" && module.exports,
    Os = node ? require("./os.js") : root.Os;
  const DATA = "~/Library/Application Support/Chilli",
    RUN = 'open -n -a "Chilli Terminal" --args ';
  // features that do not exist on a Mac
  const GONE = [];
  // beginning of the original text -> the whole text on a Mac ("" = left out)
  const SAY = [
    ["It counts for new shells: zsh and bash", "It counts for new shells: zsh and bash. fish keeps its own prompt."],
    ["Open with Chilli in Windows Explorer", "Open with Chilli in Finder"],
    ['Adds "Open with Chilli"', '"Open with Chilli" on folders in Finder opens a shell there.'],
    [
      "Settings > System > Open with Chilli",
      "Right-click a folder > Services > Open with Chilli. Turn it off or on in System Settings > Keyboard > Keyboard Shortcuts > Services > Files and Folders.",
    ],
    [
      "scripts\\measure-ram.ps1 shows",
      "scripts/measure-ram-mac.sh shows the private memory of each Chilli process, to compare settings.",
    ],
    ["powershell -NoProfile -File scripts\\measure-ram", "scripts/measure-ram-mac.sh"],
    [
      "Close the window with the x",
      "Close the window with the red button: your sessions keep running, until you restart or shut down the Mac.",
    ],
    ["Title bar x", "Red button in the title bar"],
    [
      "Use the buttons at the top right",
      "Use the red, yellow and green buttons at the top left, or double-click empty space in the title bar.",
    ],
    [
      'Add for example "keys"',
      'Add for example "keys": {"help": "cmd+shift+h"} to config.json, then palette > Reload settings.',
    ],
    ["Agents installed with npm also start on a Windows", ""],
    ['"Start it anyway" is for a command', '"Start it anyway" is for a command that your own shell profile defines.'],
    [
      "Which shell starts:",
      'Which shell starts: "shell" in config.json. "auto" (default) uses your own login shell (zsh, bash or fish). The full path of another shell works too.',
    ],
    [
      "Terminals and files on your own other computers",
      "Terminals and files on your own other computers, through the SSH program that comes with macOS. No account, nobody in between.",
    ],
    [
      '"Desktop pop-ups" turns the Windows messages',
      '"Desktop pop-ups" turns the notifications on or off; "Send a test notification" shows one, so you know they work.',
    ],
    [
      "To add an agent, put an entry",
      'To add an agent, put an entry under "agents" in config.json: id, name, process (the names of its program with .exe at the end, also on a Mac), title and screen patterns. See docs/AGENTS.md.',
    ],
    [
      "Files: %APPDATA%\\Chilli\\workspaces",
      "Files: " + DATA + "/workspaces/*.emws (with a .bak). Details: docs/WORKSPACES.md.",
    ],
    [
      "chilli-cli new --cwd C:\\work\\app",
      'chilli-cli new --cwd ~/work/app --name tests --json, then chilli-cli send <id> "npm test" --enter.',
    ],
    [
      "It talks only to a pipe owned",
      "It talks only to the Chilli of your own Mac user account. An older session host answers host_too_old until it is restarted. Details: docs/CLI.md.",
    ],
    ["Command line (chilli-cli.cmd)", "Command line (chilli-cli)"],
    [
      "While an agent works, Windows does not",
      "While an agent works, your Mac does not go to sleep. When all are finished or wait for you, it may sleep again.",
    ],
    [
      "Shift+Enter types a new line in Claude's prompt; Ctrl+B",
      "⇧↩ types a new line in Claude's prompt. Every key with ⌃ goes to Claude, so ⌃B is Claude's own \"run in background\".",
    ],
    ["Ctrl+B there is Claude's own key", "The sessions panel has its own key, ⌘B."],
    ["Ctrl+B (in a Claude session)", "⌃B"],
    [
      "Right-click a tab: Close tab, Close other tabs",
      "Right-click a tab: Close tab, Close other tabs, Close all tabs. ⌘W closes the active tab while the focus is in the viewer; in the terminal it closes the session (asks first).",
    ],
    [
      "Open in viewer, Edit in Chilli, Open in external editor",
      'Open in viewer, Edit in Chilli, Open in external editor ("editor" in config.json; empty = the text editor of your Mac), Open with default app, Show in Finder, Copy path.',
    ],
    [
      "Ctrl+S save, Ctrl+Z / Ctrl+Y",
      "⌘S save, ⌘Z / ⇧⌘Z undo / redo, ⌘F find (↩ / ⇧↩, F3), ⌘L go to line, Tab inserts a tab, Esc closes the find bar.",
    ],
    [
      "Scripts (.ps1 .bat",
      'Scripts (.sh .command .py .js .rb ...) open as text with a yellow "Script: Chilli never runs it" line.',
    ],
    [
      "Click a path (path:line or",
      "Click a path (path:line or file(line,col) jumps to the line). Full paths, quoted paths with spaces, ~/..., ./ and ../ paths (from the session's folder) and file:/// work; a path that wraps onto the next line is one link.",
    ],
    [
      "Ctrl+V with copied files",
      "⌘V with copied files pastes their paths; a copied image is saved as a PNG and its path pasted.",
    ],
    [
      "The file is also kept for 10 minutes",
      "The file is also kept for 10 minutes in a private folder (" +
        DATA +
        "/preview-shots) and deleted when the window closes.",
    ],
    [
      "It pauses by itself on loops",
      "It pauses by itself on loops, no progress for 30 minutes, a stuck worker, or Claude usage at 85%. The final summary is saved in " +
        DATA +
        "/watchers.",
    ],
    ["PowerShell: $env:CHILLI_SESSION_ID", "In a shell or script: $CHILLI_SESSION_ID."],
    [
      "Set for PowerShell and cmd sessions",
      "Set for shell sessions, Claude sessions and command launchers started by this window; sessions that were already running keep no value.",
    ],
    [
      "Every call is logged without content",
      "Every call is logged without content in " +
        DATA +
        "/logs/preview-agent.log. Details: docs/BROWSER-AGENT-API.txt.",
    ],
    [
      "What a button on your page does",
      "What a button on your page does, it really does, also when an agent clicks it. A left click on a button, link or field of a page of this Mac, in an incognito tab of the agent, is a real one; other clicks and all keys are made inside the page, so a page that takes only a real mouse or keyboard does not react. Some calls are not possible on a Mac; chilli-cli preview help lists them.",
    ],
    ["It uses more memory while it is open", "Needs macOS 14 or newer. Passwords are not saved."],
    ["Alt+Shift+Arrows, or Ctrl+Alt+Arrows", "⌥⌘ and an arrow key."],
    ["Ctrl+Alt+Shift+Right/Down", "⌃⌘→ and ⌃⌘↓ = bigger, ⌃⌘← and ⌃⌘↑ = smaller."],
    ["Inside the built-in editor Ctrl+Shift+Z", ""],
    [
      "New sessions can open next to the focused pane",
      "New sessions can open next to the focused pane instead of on their own: from the + menu, the new-session keys, your launchers and the command line.",
    ],
    [
      "One launch only: chilli.cmd",
      "One launch only: " + RUN + "--claude --cwd ~/code/app --split right (or down), whatever the setting.",
    ],
    [
      "Press the shortcut or the panel button in the title bar. In a Claude",
      "Press the shortcut or the panel button in the title bar.",
    ],
    ["Type to search; Up/Down move", "Type to search; Up/Down move, Enter opens, Esc closes. F1 opens the help too."],
    [
      "Right-click copies the selection",
      "Right-click copies the selection (or pastes when nothing is selected); ⌘C copies a selection, ⌘V pastes.",
    ],
    ["Select text and right-click", "Select text and right-click, or press ⌘C. ⌃C always goes to the program."],
    ["Ctrl+V or right-click pastes", "⌘V or right-click pastes. ⌘A selects everything in the terminal, ⌘K clears it."],
    ["Ctrl+C (with a selection)", ""],
    ["Ctrl+V", ""],
    [
      "Pasting several lines into a program",
      "Pasting several lines into a program that runs each line at once asks first and shows what will run.",
    ],
    ["Shift + mouse wheel (or Alt", "Shift + mouse wheel (or Option + wheel) scrolls about 10 lines per notch."],
    ["Renderer and GPU", "Renderer"],
    [
      "WebGL (default) draws box lines",
      "WebGL (default) draws box lines and powerline arrows exactly; DOM uses about 40 MB less memory.",
    ],
    ['"engine.gpu": true, or Settings', ""],
    [
      "This computer (processor",
      "This computer (processor, memory, swap, disks, battery) and what uses it: Chilli's parts and each session with every program it started. Clear background history.",
    ],
    ['"Free memory" moves idle', '"Clear background history" drops the scrollback of other sessions.'],
    ["If GPU rendering is on and heavy", ""],
    [
      "PowerShell tells Chilli its current folder",
      "Your shell tells Chilli its current folder, so session names, the file explorer and relative paths follow you.",
    ],
    [
      "Nothing to do in PowerShell",
      "Nothing to do in zsh, bash and fish. The folder chip in the status bar opens it in Finder.",
    ],
    [
      "powershell -NoProfile -File scripts\\test-instance",
      "Start the app from a terminal with CHILLI_PROFILE=test in front of the command.",
    ],
    [
      '"engine.devtools": true turns on',
      '"engine.devtools": true lets Safari inspect the page (Safari > Develop > your Mac > Chilli Terminal), from the next start of the window. Off by default.',
    ],
    [
      "--add-dir: a full local folder",
      '--add-dir: a full folder path that exists (no network folder, no relative path, no . or .., no quotes or & | < > ^ % ! ; $ `). A folder with spaces goes in double quotes: --add-dir "/Users/you/my work". Checked again when the session starts.',
    ],
    [
      "Start sessions or run window actions",
      "Start sessions or run window actions from a terminal or script. The short form of each line starts with: " +
        RUN.trim(),
    ],
    [
      'chilli.cmd --claude --cwd "C:\\code\\app" --name',
      '--claude --cwd ~/code/app --name "app" --prompt "Review my last commit"  (Claude session)',
    ],
    ['chilli.cmd --cwd "C:\\code\\app"  (shell)', "--cwd ~/code/app  (shell)         notes.md  (open in the viewer)"],
    [
      "chilli.cmd --action NAME",
      "--action NAME runs a window action: any shortcut name (palette, settings, zen ...), help, help:<id>, settings:<section>, theme:<name>, group:<name>, open:<path>, bell, memPanel, notify-test, cardMenu, closeOverlays, closeAllTabs, quitAll, chat, activity.",
    ],
    [
      "Pane keys only work inside a split; Ctrl+B",
      "Pane keys only work inside a split; F1 goes to full-screen programs.",
    ],
    [
      "Each build sits in its own folder",
      "Close the window (sessions keep running), put the older Chilli Terminal back in Applications and open it; nothing in your sessions is lost.",
    ],
    ["Keep the folder of the old version", "Keep a copy of the old app until you are happy with the new one."],
    ["The old version's folder", "Applications folder"],
    ["Ctrl+B (Claude session)", "⌃ and a letter"],
    ["Goes to Claude (run in background)", "Always goes to the program in the terminal"],
    ["Ctrl+C with a selection", "⌘A / ⌘K"],
    ["Editor: Ctrl+Z / Ctrl+Y", "Editor: ⌘Z / ⇧⌘Z"],
    ["Paste guard for multi-line paste", "Paste guard for multi-line paste."],
    ["Split panes (Ctrl+Shift+D", "Split panes (⌘D / ⇧⌘D)."],
    [
      "New sessions can open as a split next to",
      "New sessions can open as a split next to the focused pane (Settings > Layout & size), or for one launch with --split right|down.",
    ],
    ["The Chilli logo everywhere", "The Chilli logo everywhere: app icon, title bar, About, help and the phone page."],
    [
      "Path links also work for wrapped lines",
      "Path links also work for wrapped lines, quoted paths with spaces, ~, ./ and ../, file:/// and file(line,col).",
    ],
    [
      "Localhost preview pane for your dev server",
      "Localhost preview pane for your dev server (⇧⌘U), isolated, with console and network.",
    ],
  ];
  const FIXED = [
    ["⌘← / ⌘→", "Start / end of the line"],
    ["⌥← / ⌥→", "One word back / on"],
    ["⌘⌫ / ⌥⌫", "Delete to the start of the line / one word"],
  ];
  const say = s => {
    const r = SAY.find(x => s.startsWith(x[0]) && (x[0].length > 8 || s === x[0]));
    return r
      ? r[1]
      : Os.text(
          s
            .replace(/%(?:LOCAL)?APPDATA%\\Chilli((?:\\[\w.*-]+)*)/g, (m, p) => DATA + p.replace(/\\/g, "/"))
            .replace(/\b(logs|docs)\\/g, "$1/")
            .replace(" (DPAPI)", "")
            .replace("taskbar", "Dock"),
        );
  };
  const list = l => l.map(say).filter(Boolean);
  // features that only a Mac has
  const ADD = [
    {
      id: "default-terminal",
      cat: "settings",
      name: "Default terminal",
      what: "Opens .command and .tool files, programs without a file ending and ssh:// links in Chilli. It asks before it runs or connects.",
      how: [
        'Settings > System > "Make Chilli the default". "Go back to …" gives them to the app that had them before.',
        "Downloaded files are not run by Chilli: read them, then run them yourself in a session.",
        "Programs that call Apple's Terminal by name still open that one. Shell scripts (.sh) keep opening in your editor.",
      ],
      where: "Settings > System",
      settings: [["system", ""]],
      tryIt: { k: "settings", sec: "system", row: "" },
    },
  ];
  function apply(H) {
    for (let i = H.ENTRIES.length; i--;) {
      const e = H.ENTRIES[i];
      if (GONE.includes(e.id)) {
        H.ENTRIES.splice(i, 1);
        continue;
      }
      for (const k of ["name", "what", "where"]) if (e[k]) e[k] = say(e[k]);
      for (const k of ["how", "fixed", "palette"]) if (e[k]) e[k] = list(e[k]);
      if (e.keys) e.keys = e.keys.filter(k => !Os.KEYS[k] || Os.KEYS[k][1]);
      if (e.config) e.config = e.config.filter(k => k !== "engine.gpu" && k !== "engine.extraFlags");
      if (e.actions) e.actions = e.actions.filter(k => k !== "memFree");
      if (e.settings) e.settings = e.settings.filter(s => s[1] !== "Smooth pages");
    }
    for (const r of H.FIXED_KEYS) {
      if (r[0] === "Ctrl+C with a selection") r[1] = "Select all / clear the terminal";
      r[0] = r[0] === "Ctrl+V" ? "⌘V" : say(r[0]);
      r[1] = say(r[1]);
    }
    H.ENTRIES.push(...ADD);
    H.FIXED_KEYS.push(...FIXED);
    for (const w of H.WHATS_NEW) w.items = list(w.items);
    for (const t of H.TOUR) {
      t.t = say(t.t);
      t.x = say(t.x);
    }
    return H;
  }
  if (node) module.exports = { apply, SAY, GONE };
  else apply(root.HelpData);
})(typeof window !== "undefined" ? window : this);
