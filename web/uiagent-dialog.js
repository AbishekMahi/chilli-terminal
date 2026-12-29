/* Reading a question on a session's screen, masking secrets, and the bytes of keys, for the manager ops
   (docs/UI-AGENT-API.txt "MANAGER OPS"). Loaded by ui-agent.js on first use and by tests/test-uiagent-dialog.js in node with fixture screens. No DOM, no terminal access.
   recognize(lines, cur) -> {kind:"tool", tool, detail[], question, options[{n,label,role}], yes, region[]} | {kind:"none"}
                            | {kind:"other"}   lines = the visible screen (logical lines, top to bottom), cur = the cursor's
                            line index. Only a Claude Code tool permission dialog is "tool"; trust / bypass / MCP-server /
                            login / theme / password / sudo / ssh / PowerShell confirms and generic selectors are never "tool".
   redact(s)  best-effort secret masking (sk-, ghp_/gho_/github_pat_, Bearer, password=, AWS keys, private key blocks)
   clean(s,n) control / bidi / zero-width characters out, capped
   hash(s)    a short stable hash (hex) of a dialog region: binds `answer` to what `prompt` showed
   keyBytes(name, appCursor)  the bytes a whitelisted key sends (the same bytes xterm sends for the real key) */
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else root.UiAgentDialog = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";
  const clean = (s, max) =>
    String(s == null ? "" : s)
      .replace(/[\u0000-\u0008\u000b-\u001f\u007f-\u009f]/g, " ")
      .replace(
        /(?:[\u00ad\u061c\u115f\u1160\u17b4\u17b5\u180b-\u180e\u200b-\u200f\u2028-\u202e\u2060-\u206f\u3164\ufe00-\ufe0f\ufeff\uffa0]|\udb40[\udc00-\udfff])/g,
        "",
      )
      .slice(0, max || 4000);
  // narrow masks (safe for a permission dialog's command: they replace only the secret value itself)
  const KEYWORD =
    /password|passwd|passphrase|pwd|secret|token|api[_-]?key|private[_-]?key|account[_-]?key|access[_-]?key|auth|bearer|credential|cookie|session[_-]?id/i;
  const NARROW = [
    [
      /-----BEGIN [A-Z ]{0,40}PRIVATE KEY(?: BLOCK)?-----[\s\S]{0,20000}?-----END [A-Z ]{0,40}PRIVATE KEY(?: BLOCK)?-----/g,
      "[redacted private key]",
    ], // complete blocks only
    [/\beyJ[A-Za-z0-9_-]{8,2000}\.[A-Za-z0-9_-]{8,2000}\.[A-Za-z0-9_-]{8,2000}/g, "[redacted jwt]"],
    [/(\b[a-z][a-z0-9+.-]{1,20}:\/\/[^\s:@\/]{1,100}:)([^\s@\/]{1,200})@/gi, "$1[redacted]@"],
    [
      /(\bAuthorization[ \t]{0,5}[:=][ \t]{0,5}["']?[ \t]{0,5}(?:Bearer|Basic|token)?[ \t]{0,5})[A-Za-z0-9._~+\/=\-]{8,2000}/gi,
      "$1[redacted]",
    ],
    [/\bsk-(?:ant-|proj-|live_|test_)?[A-Za-z0-9_\-]{12,500}/g, "sk-[redacted]"],
    [/\b(gh[pousr]_[A-Za-z0-9]{16,500}|github_pat_[A-Za-z0-9_]{20,500})/g, "gh_[redacted]"],
    [/\b((?:sk|pk|rk|whsec)_(?:live_|test_)?)[A-Za-z0-9]{12,500}/g, "$1[redacted]"],
    [/\bAIza[A-Za-z0-9_-]{30,60}/g, "AIza[redacted]"],
    [/\b(glpat-|npm_|pypi-|dop_v1_|hf_|SG\.)[A-Za-z0-9_.-]{16,500}/g, "$1[redacted]"],
    [/\b((?:Set-)?Cookie[ \t]{0,5}:[ \t]{0,5})[^\n"']{1,2000}/gi, "$1[redacted]"],
    // a secret given as the next word: --password X, --token X, -u user:pass (curl), docker login -p X
    [
      /(--?(?:password|passwd|pass|token|secret|api-?key|access-?key|auth-?token)[ \t]{1,5})(?!\[redacted)("[^"\n]{1,500}"|'[^'\n]{1,500}'|[^\s"']{1,500})/gi,
      "$1[redacted]",
    ],
    [/(\bcurl\b[^\n]{0,1000}?[ \t](?:-u|--user)[ \t]{0,5}["']?[^\s:"']{1,100}:)([^\s"']{1,300})/g, "$1[redacted]"],
    [/(\blogin\b[^\n]{0,300}?[ \t]-p[ \t]{0,5})([^\s]{1,300})/g, "$1[redacted]"],
    [/\b(xox[abpr]-[A-Za-z0-9-]{10,500})/g, "xox-[redacted]"],
    [/\b(AKIA|ASIA)[A-Z0-9]{16}\b/g, "AKIA[redacted]"],
    [/(\bBearer[ \t]{1,5})[A-Za-z0-9._~+\/=\-]{8,2000}/gi, "$1[redacted]"],
    // key = value / key: value where the KEY NAME holds a secret word (bounded, anchored, keyword tested in a
    // callback, so a long line of "token" repeats stays linear)
    [null, s => maskKeyValues(s)],
  ];
  // a scan that matches only KEY + separator. A secret key name masks its whole value (a closed quote
  // = up to the quote; anything else = the full non-space run); any other key consumes nothing, so a secret inside its
  // value (?token=..., $env:TOKEN="...", file:API_KEY=...) is still found. Linear: lastIndex only moves forward.
  const KV = /(?<![\w.-])([\w.-]{1,80})(["']?[ \t]{0,5}[=:][ \t]{0,5})/g;
  function maskKeyValues(s) {
    let out = "",
      from = 0,
      m;
    KV.lastIndex = 0;
    while ((m = KV.exec(s))) {
      const end = m.index + m[0].length;
      if (!KEYWORD.test(m[1])) {
        if (KV.lastIndex === m.index) KV.lastIndex++;
        continue;
      }
      let ve = end;
      const q = s[end];
      if (q === '"' || q === "'") {
        const c = s.indexOf(q, end + 1),
          nl = s.indexOf("\n", end + 1);
        ve = c > 0 && (nl < 0 || c < nl) ? c + 1 : -1;
      }
      if (ve === end || ve < 0) {
        ve = end;
        while (ve < s.length && !/\s/.test(s[ve])) ve++;
      } // unquoted / unterminated: the full non-space run
      if (ve === end) continue;
      if (s.slice(end, ve).startsWith("[redacted")) {
        KV.lastIndex = ve;
        continue;
      }
      out += s.slice(from, end) + "[redacted]";
      from = ve;
      KV.lastIndex = ve;
    }
    return out + s.slice(from);
  }
  // wide masks for read only: a key block cut by the window (BEGIN without END, END without BEGIN)
  // and passwords with blanks or a second @. Not for a permission prompt: up to the last @ of a line can hide part of a command
  const WIDE = [
    [
      /(\b[a-z][a-z0-9+.-]{1,20}:\/\/)([^\s:@\/"'<>]{0,100}):([^\n]{1,500})@/gi,
      (m, a, u, p) => (/^(?:localhost|.*\..*)$/.test(u) && /^\d{1,5}\//.test(p) ? m : a + u + ":[redacted]@"),
    ],
    [
      /((?:^|\s)(?:-[a-z]{0,10}u|--user|--proxy-user)[ \t=]{0,5}(["'])[^:"'\n]{1,100}:)[^\n]*?(\2|$)/gim,
      (m, a, q) => a + "[redacted]" + q,
    ],
    [
      /((?:^|\s)(?:-[a-z]{0,10}u|--user|--proxy-user)[ \t=]{0,5}[^\s:"']{1,100}:)(?:"[^"\n]{0,500}"?|'[^'\n]{0,500}'?|[^\s"']){1,500}/gim,
      "$1[redacted]",
    ],
    [
      /^([ \t]{0,20}(?:(?:export|set|setx)[ \t]{1,5}|\$(?:env:)?)?[\w.-]{0,60}(?:passw(?:or)?d|passphrase|pwd|secret)[\w.-]{0,40}["']?[ \t]{0,10}[:=][ \t]{0,10})(?=[^\s"'][^\n]{0,500}[ \t])[^\n]+/gim,
      "$1[redacted]",
    ],
    [
      /(\b(?:mysql\w{0,20}|mariadb[\w-]{0,20}|sshpass|7z)\b[^|;&\n]{0,300}?\s-p)(?:"[^"\n]{1,500}"?|'[^'\n]{1,500}'?)/g,
      "$1[redacted]",
    ],
    [/-----BEGIN [A-Z ]{0,40}PRIVATE KEY(?: BLOCK)?-----[\s\S]*$/, "[redacted private key]"],
    [/^[\s\S]*?-----END [A-Z ]{0,40}PRIVATE KEY(?: BLOCK)?-----/, "[redacted private key]"],
  ];
  // before any pattern runs: the newest 64 KB, cut only on a line boundary (a cut inside a value could leave half a
  // secret that no longer matches), and a line over 2000 characters is replaced by a placeholder (never its first part)
  const capText = s => {
    s = String(s == null ? "" : s);
    if (s.length > 65536) {
      s = s.slice(-65536);
      const nl = s.indexOf("\n");
      s = nl < 0 ? "[cut]" : "[cut]" + s.slice(nl);
    }
    return s
      .split("\n")
      .map(l => (l.length > 2000 ? "[line too long: " + l.length + " chars, not shown]" : l))
      .join("\n");
  };
  function apply(s, list) {
    for (const [re, r] of list) s = re ? s.replace(re, r) : r(s);
    return s;
  }
  function redactNarrow(s) {
    return apply(capText(s), NARROW);
  }
  // one set of rules for everything that leaves the window: the Activity / away rules (activity-model.js) come on top. Without
  // them nothing is shown (fail closed); whoever loads this file loads activity-model.js first
  const more = s => {
    const A = typeof module === "object" && module.exports ? require("./activity-model.js") : self.ActivityModel;
    if (!A) throw new Error("activity-model.js is not loaded");
    return A.redact(s).replace(/\u2022{6}/g, "[redacted]");
  }; // one mask word for agents and phones
  function redact(s) {
    return more(apply(apply(capText(s), WIDE), NARROW));
  }
  // read: redaction on the joined text (a secret split over lines, a key block), split again, capped from the end
  function readText(lines, maxBytes) {
    const red = redact(
      lines
        .slice(-400)
        .map(x => clean(x, 100000))
        .join("\n"),
    ).split("\n");
    const out = [];
    let n = 0;
    for (let i = red.length - 1; i >= 0; i--) {
      if (n + red[i].length + 1 > (maxBytes || 32768)) break;
      n += red[i].length + 1;
      out.unshift(red[i]);
    }
    return { lines: out, bytes: n };
  }
  // prompt: narrow masks only (never a mask that can swallow part of the command), and whether anything was
  // masked: `answer yes` is refused for such a dialog (the approver would not see everything that runs)
  function promptText(lines) {
    const raw = lines.map(x => clean(x, 100000)).join("\n"),
      red = redactNarrow(raw);
    return { lines: red.split("\n"), redacted: red !== raw }; // a mask or a cut line = not everything is shown
  }
  // cyrb53 (public domain): 53-bit hash as 14 hex characters
  function hash(str, seed) {
    let h1 = 0xdeadbeef ^ (seed || 0),
      h2 = 0x41c6ce57 ^ (seed || 0);
    for (let i = 0; i < str.length; i++) {
      const ch = str.charCodeAt(i);
      h1 = Math.imul(h1 ^ ch, 2654435761);
      h2 = Math.imul(h2 ^ ch, 1597334677);
    }
    h1 = Math.imul(h1 ^ (h1 >>> 16), 2246822507) ^ Math.imul(h2 ^ (h2 >>> 13), 3266489909);
    h2 = Math.imul(h2 ^ (h2 >>> 16), 2246822507) ^ Math.imul(h1 ^ (h1 >>> 13), 3266489909);
    return (4294967296 * (2097151 & h2) + (h1 >>> 0)).toString(16).padStart(14, "0");
  }
  const KEYS = { Enter: "\r", Tab: "\t", Esc: "\x1b", "Ctrl+C": "\x03" };
  const ARROWS = { Up: "A", Down: "B", Right: "C", Left: "D" };
  function keyBytes(name, appCursor) {
    if (Object.prototype.hasOwnProperty.call(KEYS, name)) return KEYS[name];
    if (Object.prototype.hasOwnProperty.call(ARROWS, name)) return (appCursor ? "\x1bO" : "\x1b[") + ARROWS[name];
    return null;
  }

  // ---------- the dialog recogniser ----------
  const inner = l =>
    String(l)
      .replace(/^\s*[│┃|]\s?/, "")
      .replace(/\s*[│┃|]\s*$/, "");
  const BOX_TOP = /^\s*[╭┌]─{3,}/,
    BOX_BOTTOM = /^\s*[╰└]─{3,}/,
    RULE = /^\s*[─━]{20,}\s*$/;
  // the question line of a tool permission dialog (Claude Code: "Do you want to proceed?", "Do you want to make this edit
  // to x?", "Do you want to create x?", "Do you want to allow Claude to fetch this content?")
  const QUESTION =
    /^\s*Do you want to (?:proceed|make this edit to .{1,200}|create .{1,200}|edit .{1,200}|write .{1,200}|delete .{1,200}|overwrite .{1,200}|allow Claude to (?:fetch|use|run|search) .{1,200}|run .{1,200}|fetch .{1,200})\?\s*$/i;
  const OPTION = /^\s*([❯›>])?\s*([1-9])\.\s+(\S.*?)\s*$/;
  const FOOTER =
    /Esc to cancel|Enter to (?:select|confirm)|Tab to (?:amend|add)|ctrl\+e to explain|↑\/↓ to (?:select|navigate)/i;
  // never a tool dialog, whatever the shape: first-run screens, trust, MCP server approval, logins, secrets, ssh, PowerShell
  // the header of a tool dialog names a tool (Claude Code: "Bash command", "Edit file", "Create file", "Write", "Fetch",
  // "Web fetch", "Read file", "Tool use", "PowerShell command", "Search", "Glob", "Grep", "Notebook edit", "Task")
  const TOOL_HEADER =
    /^(?:Bash|PowerShell|Shell|Edit|Create|Write|Read|Fetch|Web ?fetch|Web ?search|Search|Glob|Grep|List|Tool use|Notebook|Task|MultiEdit|Delete|Overwrite)\b[\w -]{0,40}$/i;
  const NEVER =
    /trust (?:the files|this folder|the folder)|Do you trust|bypass|dangerously|Yes, I accept|I accept|MCP server|\.mcp\.json|all future MCP|Select login|log ?in|sign ?in|theme|password|passphrase|\bPIN\b|sudo|runas|host key|fingerprint|continue connecting|Yes to All|\[Y\]\s*Yes|\(default is "|API key|auto-?update|enable .{0,20}mode/i;

  // lines inside a command can draw their own rule line, tool header and harmless command, and pose as the
  // top of the dialog. So nothing above the chosen top (screen AND scrollback) may look like the start of a tool dialog.
  const TOOL_START =
    /^(?:Bash|PowerShell|Shell|Edit|Create|Write|Read|Fetch|Web ?fetch|Web ?search|Search|Glob|Grep|List|Tool use|Notebook|Task|MultiEdit|Delete|Overwrite|Run|Monitor|Use|Skill|Background|Kill|Agent|MCP|Command|Execute|Start|Exit|Enter)\b/i;
  function dialogStartsIn(lines) {
    for (let k = 0; k < lines.length; k++) {
      const s = String(lines[k]);
      if (!/[─━]{3}/.test(s) || !(BOX_TOP.test(s) || RULE.test(s))) continue;
      for (let j = k + 1, seen = 0; j < lines.length && seen < 3; j++) {
        const t = inner(lines[j]).trim();
        if (!t) continue;
        seen++;
        if (TOOL_START.test(t)) return true;
      }
    }
    return false;
  }
  // Claude itself shortened the text ("… +12 lines", "ctrl+o to expand"): not everything is shown
  const SHORTENED =
    /(?:…|\.\.\.)\s*\(?\+?\s*\d+\s+(?:more\s+)?(?:lines?|characters?|chars?)\b|\bctrl\+[a-z] to (?:expand|see|show|view)|\btruncated\b/i;

  function recognize(lines, cur, cols, above) {
    // above: the scrollback before the screen (optional; the page passes it)   // cols: the terminal width (optional; the page passes it)
    if (!Array.isArray(lines) || !lines.length) return { kind: "none" };
    const L = lines.map(x => clean(x, 2001)); // a line over 2000 characters is cut: promptText then reports redacted
    // the last question line on the screen
    let q = -1;
    for (let i = L.length - 1; i >= 0; i--)
      if (QUESTION.test(inner(L[i]))) {
        q = i;
        break;
      }
    if (q < 0) return { kind: "none" };
    // numbered options right below it (blank lines allowed between the question and option 1)
    let i = q + 1;
    while (i < L.length && !inner(L[i]).trim()) i++;
    const opts = [];
    let marks = 0;
    for (; i < L.length; i++) {
      const m = OPTION.exec(inner(L[i]));
      if (!m) break;
      if (+m[2] !== opts.length + 1) return { kind: "other" };
      if (m[1]) marks++;
      opts.push({ n: +m[2], label: m[3].replace(/\s+$/, "") });
    }
    if (opts.length < 2 || opts.length > 5 || marks !== 1) return { kind: "other" };
    if (!/^Yes\b/i.test(opts[0].label) || !opts.some(o => /^No\b/i.test(o.label))) return { kind: "other" }; // a tool dialog starts with Yes and has a No
    const lastOpt = i - 1;
    // below the options: at most 6 lines of box bottom / footer / blank, then nothing but blank lines to the screen end
    let footer = false,
      bottom = -1,
      end = lastOpt;
    for (let k = lastOpt + 1; k < L.length; k++) {
      const s = L[k],
        t = inner(s).trim();
      if (!t || /^[│┃|\s]*$/.test(s)) continue;
      if (k - lastOpt > 6) return { kind: "other" };
      if (BOX_BOTTOM.test(s) && bottom < 0) {
        bottom = k;
        end = k;
        continue;
      }
      if (FOOTER.test(t)) {
        footer = true;
        end = k;
        continue;
      }
      return { kind: "other" }; // more output below the dialog: not a live dialog (e.g. text in a reply)
    }
    // the top: a box top (╭───) or a rule line (────) within 30 lines above the question
    let top = -1,
      boxed = false;
    for (let k = q - 1; k >= 0 && k >= q - 30; k--) {
      if (BOX_TOP.test(L[k])) {
        top = k;
        boxed = true;
        break;
      }
      if (RULE.test(L[k])) {
        top = k;
        break;
      }
    }
    if (top < 0) return { kind: "other" }; // the top scrolled off the screen, or no structure
    if (boxed && bottom < 0) return { kind: "other" }; // a box must be closed
    if (!boxed && !footer) return { kind: "other" }; // a rule-line dialog must have its footer (Esc to cancel ...)
    if (boxed) for (let k = top + 1; k < bottom; k++) if (!/^\s*[│┃|]/.test(L[k])) return { kind: "other" }; // every row inside the box
    if (typeof cur === "number" && cur >= 0 && cur < top) return { kind: "other" }; // the cursor sits above it: not the input position
    if (/^\s/.test(L[top])) return { kind: "other" }; // Claude draws its frame from column 0; command text is indented
    if (dialogStartsIn((Array.isArray(above) ? above : []).concat(L.slice(0, top)))) return { kind: "other" };
    const region = L.slice(top, end + 1);
    // hidden: characters were removed (invisible / control) or Claude shortened the text: what runs is not what is shown
    const hidden =
      lines.slice(top, end + 1).some((x, n) => String(x == null ? "" : x).slice(0, 2001) !== region[n]) ||
      region.some(x => SHORTENED.test(x)) ||
      (!boxed && region.some(x => inner(x).trim() !== x.trim())); // a | at the edge of a row without a box is command text, not a frame
    if (region.length > 40) return { kind: "other" };
    // header (the tool) = the first non-empty line inside; detail = the lines between it and the question (the command)
    let h = top + 1;
    while (h < q && !inner(L[h]).trim()) h++;
    if (h >= q) return { kind: "other" };
    const tool = inner(L[h]).trim();
    // screens that must never be answered are told apart by their structure (the header, the question, the
    // option labels and the lines below the options), never by words inside the command / file lines (login.ts,
    // theme.css, password-reset.tsx are normal files); the watcher policy judges the command itself
    const qFrame = inner(L[q]).replace(
      /(make this edit to|create|edit|write|delete|overwrite) .{1,200}\?\s*$/i,
      "$1 FILE?",
    ); // the file name in the question is content, not structure
    const frame = [tool, qFrame, ...opts.map(o => o.label), ...L.slice(lastOpt + 1, end + 1)];
    if (frame.some(x => NEVER.test(x))) return { kind: "other" };
    if (!TOOL_HEADER.test(tool)) return { kind: "other" };
    const detail = L.slice(h + 1, q)
      .map(x => inner(x).trim())
      .filter(Boolean);
    // text a program printed cannot pass for a dialog: no second tool header / question / rule line inside it,
    // no code fence in it or just above it, and (when the width is known) the top border spans the terminal
    if (
      detail.some(x => TOOL_HEADER.test(x) && /^(Bash|PowerShell|Edit|Create|Write|Fetch|Tool use)\b/.test(x)) ||
      L.slice(top + 1, q).some(x => RULE.test(x) || BOX_TOP.test(x) || QUESTION.test(inner(x)))
    )
      return { kind: "other" };
    if (L.slice(Math.max(0, top - 3), end + 1).some(x => /^\s*(```|~~~)/.test(inner(x)))) return { kind: "other" };
    if (typeof cols === "number" && cols > 20 && L[top].trim().length < cols - 6) return { kind: "other" };
    const options = opts.map(o => ({
      n: o.n,
      label: o.label,
      role: /^Yes$/i.test(o.label) ? "yes" : /^No\b/i.test(o.label) ? "no" : "other",
    }));
    const yesL = options.filter(o => o.role === "yes");
    return {
      kind: "tool",
      tool: clean(tool, 80),
      detail: detail.slice(0, 40),
      question: inner(L[q]).trim(),
      options,
      yes: yesL.length === 1 ? yesL[0].n : null,
      region,
      hidden,
    };
  }

  // ---------- the question as Claude Code 2.1.x draws it (tests/fixtures/real-prompts) ----------
  // rows = the physical screen rows, top to bottom (never joined: a row that fills the width marks the next one "wrapped").
  //   column 0   ──────── full-width rule                 only Claude's own frame ever starts in column 0:
  //   " Bash command" / Claude's description              everything a command or a reply prints is indented
  //   column 0   ╌╌╌╌╌╌╌╌ / the command or file text / ╌╌╌╌╌╌╌╌
  //   a note, the question, options (long ones continue on the next row), and the footer ending in "esc to cancel"
  // In a short window Claude cuts the top and prints "↑ 12 more lines": that is never a complete question.
  // -> {kind:"tool", tool, about, command[], note, question, options, yes, region, hidden, wrapped, detail} | none | other
  const R_RULE = /^─{10,}$/,
    R_DASH = /^╌{10,}$/,
    R_OPT = /^ ([❯> ]) ([1-9])\. (\S.*)$/,
    R_CUT = /[↑↓]\s*\d+ more lines?/;
  function recognizeRows(input, cols) {
    if (!Array.isArray(input) || !input.length || !(cols >= 20)) return { kind: "none" };
    const L = input.map(x => clean(x, 2001).replace(/\s+$/, "")),
      other = why => ({ kind: "other", why });
    let f = L.length - 1;
    while (f >= 0 && !L[f]) f--;
    if (f < 0) return { kind: "none" };
    // a narrow window may wrap the footer over two rows
    let foot = L[f].trim(),
      f0 = f;
    if (!/ · /.test(foot) && f > 0 && L[f - 1]) {
      f0 = f - 1;
      foot = L[f0].trim() + " " + foot;
    }
    if (!/^(?:[^·]{1,40} · ){0,4}esc to cancel$/i.test(foot)) {
      f0 = f;
      foot = L[f].trim();
      if (!/^(?:[^·]{1,40} · ){0,4}esc to cancel$/i.test(foot)) return { kind: "none" };
    }
    const wide = x => x.length >= cols - 2;
    let top = -1;
    for (let i = f0 - 1; i >= 0; i--)
      if (R_RULE.test(L[i]) && wide(L[i])) {
        top = i;
        break;
      }
    if (top < 0) return other("no top");
    const region = L.slice(top, f + 1);
    if (region.some(x => R_CUT.test(x) && !/^ │/.test(x))) return other("cut");
    if (region.length > 200) return other("long");
    // inside the frame nothing but the two dashed rules may stand in column 0
    const dash = [];
    for (let i = top + 1; i <= f; i++) {
      if (!L[i] || L[i][0] === " ") continue;
      if (R_DASH.test(L[i]) && wide(L[i])) dash.push(i);
      else return other("column 0");
    }
    if (dash.length !== 2) return other("shape");
    const [d1, d2] = dash;
    // the options: the last block of rows before the footer
    let b = f0 - 1;
    while (b > d2 && !L[b]) b--;
    let a = b;
    while (a - 1 > d2 && L[a - 1]) a--;
    const opts = [];
    let q = "",
      marks = 0;
    for (let i = a; i <= b; i++) {
      const m = R_OPT.exec(L[i]);
      if (m) {
        if (+m[2] !== opts.length + 1) return other("numbers");
        if (m[1] !== " ") marks++; // Claude on Windows draws ">"
        opts.push({ n: +m[2], label: m[3] });
      } else if (!opts.length) q = (q + " " + L[i].trim()).trim();
      else if (/^ {6,}\S/.test(L[i])) opts[opts.length - 1].label += " " + L[i].trim();
      else return other("options");
    }
    if (opts.length < 2 || opts.length > 6 || marks !== 1 || !QUESTION.test(q)) return other("options");
    if (
      opts[0].label !== "Yes" ||
      opts.filter(o => /^No\b/.test(o.label)).length !== 1 ||
      !/^No\b/.test(opts[opts.length - 1].label)
    )
      return other("options");
    const text = (x, y) => {
      const o = [];
      for (let i = x; i < y; i++) if (L[i]) o.push(L[i].trim());
      return o;
    };
    const head = top + 1,
      tool = clean((L[head] || "").trim().split(/ · |\s{2,}/)[0], 80);
    if (!/^ \S/.test(L[head] || "") || !TOOL_HEADER.test(tool)) return other("tool");
    const header = L[head].trim(),
      about = text(head + 1, d1),
      note = text(d2 + 1, a).join(" ");
    // the command exactly as shown: one leading column dropped, or Claude's "│ " rail in front of every row
    const body = L.slice(d1 + 1, d2),
      rail = body.length > 0 && body.every(x => /^ │/.test(x)),
      command = body.map(x => (rail ? x.replace(/^ │ ?/, "") : x.slice(1)));
    if (!command.some(x => x.trim())) return other("empty");
    const qFrame = q.replace(/(make this edit to|create|edit|write|delete|overwrite) .{1,200}\?$/i, "$1 FILE?");
    if (
      [L[head], qFrame, foot]
        .concat(opts.map(o => o.label.replace(/(don't ask again for|always allow access to) .*/i, "$1")))
        .some(x => NEVER.test(x))
    )
      return other("never");
    const hidden =
      input.slice(top, f + 1).some((x, i) => String(x == null ? "" : x).replace(/\s+$/, "") !== region[i]) ||
      region.some(x => SHORTENED.test(x)) ||
      command.some(x => /(?:…|\.\.\.)$/.test(x)) ||
      about.some(x => /…$/.test(x));
    const isCmd = /command|shell/i.test(tool),
      wrapped = rail ? command.some((x, i) => i > 0 && x[0] === " ") : isCmd && command.length > 1;
    const options = opts.map(o => ({
      n: o.n,
      label: o.label,
      role: o.label === "Yes" ? "yes" : /^No\b/.test(o.label) ? "no" : "other",
    }));
    return {
      kind: "tool",
      real: true,
      tool,
      header,
      about: about.join(" "),
      command,
      note,
      question: q,
      options,
      yes: 1,
      region,
      hidden,
      wrapped,
      detail: (isCmd ? [] : about).concat(command.map(x => x.trim()).filter(Boolean)),
    };
  }

  // may the agent / watcher path say yes? (r.full is set by ui-agent.js) Never to the real frame: that is the user's click.
  const agentMayYes = r => !!r && r.full === true && r.real !== true && r.wrapped !== true;
  // the one exception: the window's watcher gate checked the same call in Claude's own record (a.realOk, which no
  // pipe caller can set) and the whole real frame is on the screen with exactly one plain "Yes", as option 1
  const watcherMayYes = (r, a) =>
    !!r &&
    !!a &&
    a.realOk === true &&
    r.kind === "tool" &&
    r.real === true &&
    r.full === true &&
    r.hidden === false &&
    r.note === "" &&
    r.yes === 1 &&
    r.options[0].n === 1 &&
    r.options[0].label === "Yes" &&
    r.options.filter(o => o.role === "yes").length === 1;
  return {
    watcherMayYes,
    agentMayYes,
    recognize,
    recognizeRows,
    redact,
    redactNarrow,
    readText,
    promptText,
    clean,
    hash,
    keyBytes,
  };
});
