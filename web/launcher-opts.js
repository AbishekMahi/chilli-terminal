/* Reads and checks the Claude options of a launcher. No page access, tested in tests/test-launcher-options.js. The window checks
   them again with the same rules (app/ClaudeArgs.cs). --add-dir and --dangerously-skip-permissions, which also needs the
   launcher's "I understand" seal, are allowed only here. */
(function (root) {
  "use strict";
  const PERM = ["default", "acceptEdits", "plan"],
    MAX_DIRS = 8,
    SKIP = "--dangerously-skip-permissions",
    ADD = "--add-dir";
  const ALLOWED_HINT =
    'Allowed: --model <name>, --permission-mode default|acceptEdits|plan, --resume, --continue, --add-dir "<folder>" (up to 8), --dangerously-skip-permissions (needs "I understand").';
  const SKIP_WARNING = "Claude will run commands and edit files without asking you. Only use in folders you trust.";
  const SKIP_SAFER =
    "Safer: leave this off and switch modes inside the session (Shift+Tab: accept edits / plan), or use --permission-mode acceptEdits.";
  const safeWord = s => !!s && s.length <= 64 && s[0] !== "-" && /^[A-Za-z0-9._:-]+$/.test(s);
  const DIR_FORBIDDEN = /["'\u2018\u2019\u201A\u201B\u201C\u201D\u201E\u201F`$&|<>^%!;]/;
  const CTRL = /[\u0000-\u001f\u007f-\u009f\u2028\u2029]/,
    INVIS = /[\u061C\u200B-\u200F\u2028-\u202E\u2060-\u2069\uFEFF]|\uDB40[\uDC00-\uDC7F]/;
  const SAFE = typeof module !== "undefined" && module.exports ? require("./safe.js") : root;
  const Os = SAFE.Os,
    osT = Os.text;
  const localDrive = p => SAFE.isLocalDrivePath(p),
    plainFile = p => SAFE.isPlainFilePath(p);
  // the same rules as DirProblem in app/ClaudeArgs.cs, which also checks that the folder exists
  function dirProblem(d) {
    if (!d) return "an --add-dir folder is empty";
    if (d.length > 260) return "an --add-dir folder is longer than 260 characters";
    if (CTRL.test(d) || INVIS.test(d)) return "an --add-dir folder has control or invisible characters";
    const m = DIR_FORBIDDEN.exec(d);
    if (m) return "an --add-dir folder cannot contain " + m[0];
    if (!localDrive(d))
      return osT("an --add-dir folder must be a full local path such as C:\\work (no \\\\server, no relative path)");
    if (
      d
        .slice(Os.mac ? 1 : 3)
        .split(/[\\/]/)
        .some(p => p === "." || p === "..")
    )
      return "an --add-dir folder cannot contain . or .. parts";
    if (!plainFile(d))
      return osT("an --add-dir folder cannot use a device name (CON, NUL, COM1 ...) or end a part with a dot or space");
    return "";
  }
  // "--model opus --add-dir \"C:\\my work\" --dangerously-skip-permissions" ->
  //   {error:"", strict:"--model opus", skip:true, dirs:["C:\\my work"]}   (strict = what goes into args, the strict allow-list)
  function parseLauncherOptions(o) {
    o = String(o == null ? "" : o);
    const r = { error: "", strict: "", skip: false, dirs: [] };
    const bad = e => ((r.error = e), r);
    if (o.length > 2000) return bad("Claude options are longer than 2000 characters.");
    if (CTRL.test(o.replace(/\t/g, " "))) return bad("Claude options have control characters or line breaks.");
    const tk = [];
    for (let i = 0; i < o.length;) {
      const c = o[i];
      if (c === " " || c === "\t") {
        i++;
        continue;
      }
      if (c === '"') {
        const e = o.indexOf('"', i + 1);
        if (e < 0) return bad("A double quote in Claude options is not closed.");
        if (e + 1 < o.length && !/[ \t]/.test(o[e + 1])) return bad("Text right after a closing double quote.");
        tk.push({ v: o.slice(i + 1, e), q: true });
        i = e + 1;
        continue;
      }
      let s = i;
      while (i < o.length && !/[ \t]/.test(o[i])) {
        if (o[i] === '"') return bad("A double quote inside a word in Claude options.");
        i++;
      }
      tk.push({ v: o.slice(s, i), q: false });
    }
    const strict = [];
    for (let i = 0; i < tk.length; i++) {
      const t = tk[i];
      if (t.q) return bad("A quoted value must follow --add-dir.");
      const k = t.v;
      if (k === SKIP) {
        r.skip = true;
        continue;
      }
      if (k === ADD) {
        const n = tk[i + 1];
        if (!n || (!n.q && n.v[0] === "-")) return bad(osT('--add-dir needs a folder, e.g. --add-dir "C:\\my work".'));
        i++;
        const p = dirProblem(n.v);
        if (p) return bad(p[0].toUpperCase() + p.slice(1) + ".");
        r.dirs.push(n.v);
        continue;
      }
      if (k === "--resume" || k === "--continue") {
        strict.push(k);
        continue;
      }
      if (k === "--model") {
        const v = tk[++i];
        if (!v || v.q || !safeWord(v.v)) return bad("--model needs a model name (letters, digits . - _ :).");
        strict.push(k, v.v);
        continue;
      }
      if (k === "--permission-mode") {
        const v = tk[++i];
        if (!v || v.q || !PERM.includes(v.v)) return bad("--permission-mode must be default, acceptEdits or plan.");
        strict.push(k, v.v);
        continue;
      }
      return bad("Claude option " + k.slice(0, 40) + " is not allowed. " + ALLOWED_HINT);
    }
    if (r.dirs.length > MAX_DIRS) return bad("At most " + MAX_DIRS + " --add-dir folders.");
    r.strict = strict.join(" ");
    return r;
  }
  // what a start needs, or the reason it is refused (the window checks again: seal, folders exist, PowerShell shell)
  function launcherStartProblem(l, parsed) {
    const p = parsed || parseLauncherOptions(l && l.cmd);
    if (p.error) return p.error;
    if (p.skip && !(l && typeof l.ackSkipPermissionsSeal === "string" && l.ackSkipPermissionsSeal))
      return '--dangerously-skip-permissions needs "I understand" ticked in Settings > Launchers.';
    return "";
  }
  const api = {
    parseLauncherOptions,
    launcherStartProblem,
    dirProblem,
    LAUNCHER_ALLOWED_HINT: ALLOWED_HINT,
    SKIP_WARNING,
    SKIP_SAFER,
    LAUNCHER_MAX_DIRS: MAX_DIRS,
  };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  else Object.assign(root, api);
})(typeof window !== "undefined" ? window : this);
