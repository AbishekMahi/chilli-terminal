// Activity view, data side: turns transcript lines (JSONL) into a list of tool calls, each paired with its result, and masks
// secrets. No DOM, so tests/test-activity.js runs it under node. A transcript is untrusted text: show it with textContent
// after cleanOut() and redact().
(function (root) {
  "use strict";
  const MAX_ENTRIES = 2000; // calls kept per session (oldest dropped)
  const OUT_CAP = 200 * 1024; // characters of output kept per call
  const OUT_ALL = 8 * 1024 * 1024; // characters of output kept per session; the oldest ones keep only their start
  const OUT_OLD = 2000;
  const FIELD_CAP = 8192; // command / path / pattern text kept
  const PARTIAL_CAP = 4 * 1024 * 1024; // an unterminated line longer than this is dropped

  const KIND = {
    Bash: "cmd",
    PowerShell: "cmd",
    Read: "file",
    Edit: "file",
    Write: "file",
    MultiEdit: "file",
    NotebookEdit: "file",
    NotebookRead: "file",
    Grep: "search",
    Glob: "search",
    LS: "search",
    WebFetch: "web",
    WebSearch: "web",
    Task: "agent",
    Agent: "agent",
    BashOutput: "task",
    TaskOutput: "task",
    KillShell: "task",
    KillBash: "task",
    TaskStop: "task",
    Monitor: "task",
  };
  const kindOf = name => KIND[name] || (/^mcp__/.test(name || "") ? "mcp" : "other");

  // ANSI escapes removed (colours are not rendered), CR/LF normalised, every other control character and the bidi /
  // zero-width / tag characters dropped. Tabs and newlines stay.
  const ANSI =
    /\x1b\[[0-?]*[ -\/]*[@-~]|\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)?|\x1b[PX^_][^\x1b]*(?:\x1b\\)?|\x1b[@-Z\\-_]|\u009b[0-?]*[ -\/]*[@-~]/g;
  const CTRL = /[\x00-\x08\x0b-\x1f\x7f-\x9f]/g;
  const INVIS = /[\u061C\u200B-\u200F\u2028-\u202E\u2060-\u2069\uFEFF]|\uDB40[\uDC00-\uDC7F]/g;
  function cleanOut(s) {
    return String(s == null ? "" : s)
      .replace(ANSI, "")
      .replace(/\r\n?/g, "\n")
      .replace(CTRL, "")
      .replace(INVIS, "");
  }
  // cut to a length, never inside a word: a secret cut in two would not be masked
  const one = (s, max) => {
    s = cleanOut(s);
    max = max || FIELD_CAP;
    return s.length > max ? s.slice(0, max).replace(/\S{1,500}$/, "") : s;
  };

  // Best-effort masking of obvious secrets in what is shown, copied and searched (off with "reveal").
  const MASK = "\u2022\u2022\u2022\u2022\u2022\u2022";
  const SECRET_RES = [
    [
      /-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z ]*PRIVATE KEY-----|$)/g,
      () => "-----PRIVATE KEY " + MASK + "-----",
    ],
    [/\bsk-(?:ant-)?[A-Za-z0-9_-]{16,}/g, () => "sk-" + MASK],
    [/\b(?:gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})/g, m => m.slice(0, 4) + MASK],
    [/\bxox[abprs]-[A-Za-z0-9-]{10,}/g, m => m.slice(0, 5) + MASK],
    [/\bAIza[0-9A-Za-z_-]{30,}/g, () => "AIza" + MASK],
    [/\b(?:AKIA|ASIA)[0-9A-Z]{16}\b/g, m => m.slice(0, 4) + MASK],
    [/\beyJ[A-Za-z0-9_-]{8,2000}\.[A-Za-z0-9_-]{8,2000}\.[A-Za-z0-9_-]{8,2000}/g, () => "eyJ" + MASK],
    [/\b(Bearer|Basic|Token)(\s+)[A-Za-z0-9._~+\/=-]{12,}/gi, (m, a, b) => a + b + MASK],
    [
      /((?:password|passwd|pwd|secret|token|api[_-]?key|apikey|access[_-]?key|client[_-]?secret|aws_secret_access_key|auth)["']?\s*[=:]\s*)("[^"\n]*"|'[^'\n]*'|[^\s"',;&]+)/gi,
      (m, k, v) => k + (v[0] === '"' || v[0] === "'" ? v[0] + MASK + v[0] : MASK),
    ],
    [/(:\/\/[^\/\s:@]+:)[^@\s\/]+@/g, (m, a) => a + MASK + "@"],
  ];
  // The forms the list above misses. It rather hides too much. Every quantifier is bounded or cannot overlap, so long lines
  // stay fast.
  const VAL = "(\"(?:[^\"\\\\\\n]|\\\\.)*\"?|'[^'\\n]*'?|(?:[^\\s\"',;&|]|&(?![&\\s]))+)",
    NAME = "(?:passw(?:or)?d|passphrase|pass(?!ed|es|ing|w)|pwd|secret|token|credential|key|auth(?!or))";
  const WORD = "(?:\"(?:[^\"\\\\\\n]|\\\\.)*\"?|'[^'\\n]*'?|[^\\s\"'])+"; // one shell word, quotes inside it included
  const re = (s, f) => new RegExp(s, f || "gi"),
    keep = (m, a) => a + MASK;
  const MORE_RES = [
    [
      re("([a-z][a-z0-9+.-]{1,20}:\\/\\/)([^\\s\\/:@\"'<>]{0,100}):([^\\n]{1,500})@"),
      (m, a, u, p) => (/^(?:localhost|.*\..*)$/.test(u) && /^\d{1,5}\//.test(p) ? m : a + u + ":" + MASK + "@"),
    ], // user:pass word@x@host: up to the last @ of the line; host:8080/... stays
    [
      re(
        "^([ \\t]{0,20}(?:(?:export|set|setx)[ \\t]{1,5}|\\$(?:env:)?)?[\\w.-]{0,60}(?:passw(?:or)?d|passphrase|pwd|secret)[\\w.-]{0,40}[\"']?[ \\t]{0,10}[:=][ \\t]{0,10})(?=[^\\s\"'][^\\n]{0,500}[ \\t])[^\\n]+",
        "gim",
      ),
      keep,
    ], // PASSWORD = two words: the whole line
    [re("(\\b(?:password|pwd)\\s{0,3}=\\s{0,3})(?:\\{[^}\\n]{1,300}\\}|[^;\"'\\n]{1,300}(?=;))"), keep], // connection strings: blanks and {..} are allowed there
    [re("(<<<\\s{0,3})" + VAL), keep],
    [re("([\"'])[^\"'\\n]{1,500}\\1(\\s{0,5}\\|[^|\\n]{0,300}(?:stdin|login))"), (m, a, b) => a + MASK + a + b],
    [
      re(
        "(\\bset(?:x|-item)?\\s{1,5}[\"']?(?:env:)?[\\w.-]{0,60}" +
          NAME +
          "[\\w.-]{0,40}[\"']?\\s{1,5}(?:-value\\s{1,5})?)" +
          VAL,
      ),
      keep,
    ],
    [
      re(
        "(SetEnvironmentVariable\\(\\s{0,5}[\"'][^\"'\\n]{0,60}" +
          NAME +
          "[^\"'\\n]{0,40}[\"']\\s{0,5},\\s{0,5}[\"'])[^\"'\\n]+",
      ),
      keep,
    ],
    [re("(\\bsecret\\s{1,5}set\\b[^|;&\\n]{0,200}?\\s(?:--body|-b)[\\s=]{1,5})" + VAL), keep],
    [re("(--from-literal[=\\s]{1,5}[\"']?[^\\s=]{1,100}=)[^\\s\"']+"), keep],
    [re("(\\b(?:zip|unzip)\\b[^|;&\\n]{0,200}?\\s-P\\s?)" + VAL, "g"), keep],
    [re("(\\bnet\\s{1,5}use\\b[^|;&\\n]{0,100}?\\\\\\\\[^\\s]{1,200}\\s{1,5})(?!\\/)" + VAL), keep],
    [re("(\\bnet\\s{1,5}user\\s{1,5}[^\\s/]{1,100}\\s{1,5})(?!\\/)" + VAL), keep],
    [re("(\\bhtpasswd\\s{1,5}-\\w{0,5}b\\w{0,5}\\s{1,5}[^\\s]{1,200}\\s{1,5}[^\\s]{1,100}\\s{1,5})" + VAL), keep],
    [
      re("(hooks\\.slack\\.com\\/\\w{1,20}\\/|discord(?:app)?\\.com\\/api\\/webhooks\\/|\\/bot\\d{5,20}:)[^\\s\"'<>]+"),
      keep,
    ],
    [re("\\b(sb_secret_|SG\\.|ya29\\.|dp\\.(?:st|pt|ct|sa)\\.|re_(?=[A-Za-z_]{0,40}\\d))[\\w.-]{10,}", "g"), keep],
    [
      re("(\\b[a-z][a-z0-9+.-]{1,20}:\\/\\/)([^\\s\"'<>]{1,500})@"),
      (m, a, u) => (/^[^:@]*\/$/.test(u) ? m : a + (/^([^:\/]{1,15}):/.exec(u) || [""])[0] + MASK + "@"),
    ], // user:pass@ or token@; https://host/@scope/pkg stays
    [
      re(
        "(\\b(?:proxy-)?authorization\\\\?[\"']?\\s*[:=]\\s*\\\\?[\"']?(?:(?:bearer|basic|digest|token|apikey|negotiate)\\s+)?)[^\"'\\n]+",
      ),
      keep,
    ],
    [re("(\\b(?:set-)?cookie\\\\?[\"']?\\s*:\\s*\\\\?[\"']?)[^\"'\\n]+"), keep],
    [
      re("\\b(?:echo|printf|write-output)(\\s+)[^|\\n]{1,500}(\\|[^|\\n]{0,300}(?:stdin|login))"),
      (m, a, b) => m.slice(0, m.indexOf(a)) + a + MASK + " " + b,
    ],
    [re("((?:^|\\s)--?[\\w-]{0,40}" + NAME + "[\\w-]{0,40}(?:\\s+|=))" + VAL), keep],
    [
      re("((?:^|\\s)(?:-[a-z]{0,10}u|--user|--proxy-user)[\\s=]*([\"'])[^:\"'\\n]{0,100}:)[^\\n]*?(\\2|$)", "gim"),
      (m, a, q) => a + MASK + q,
    ],
    [re("((?:^|\\s)(?:-[a-z]{0,10}u|--user|--proxy-user)[\\s=]*[^\\s:\"']{0,100}:)" + WORD), keep],
    [
      re("(\\b(?:mysql\\w{0,20}|mariadb[\\w-]{0,20}|sshpass|7z|login)\\b(?:[^|;&\\n]{0,300}?)\\s-p\\s?)" + VAL, "g"),
      keep,
    ],
    [re("(\\bredis-cli\\b[^|;&\\n]{0,300}?\\s-a\\s?)" + VAL, "g"), keep],
    [re("(\\b(?:_authToken|_password|_auth)[\\s=:]+)" + VAL), keep],
    [re("(\\bConvertTo-SecureString\\s+(?:-String\\s+)?)" + VAL), keep],
    [re("(" + NAME + "[\\w.-]{0,40}\\\\?[\"']\\s*:\\s*\\\\?[\"'])[^\"'\\\\\\n]+"), keep], // JSON, also with escaped quotes
    [re("(" + NAME + "[\\w.-]{0,40}\\\\?[\"']?\\s{0,3}=\\s{0,3})" + VAL), keep],
    [re("((?:^|[^a-z])pat\\s{0,3}=\\s{0,3})" + VAL), keep],
    [re("([?&](?:sig|signature|code|x-amz-[\\w-]{1,40})=)[^\\s&\"']+"), keep],
    [
      re("\\b((?:sk|rk|pk)_(?:live|test)_|whsec_|glpat-|npm_|hf_|xapp-|dop_v1_|pypi-|AGE-SECRET-KEY-)[\\w-]{8,}", "g"),
      keep,
    ],
  ];
  function redact(s) {
    s = String(s == null ? "" : s);
    for (const [r, f] of MORE_RES) s = s.replace(r, f);
    for (const [re, fn] of SECRET_RES) s = s.replace(re, fn);
    return s;
  }

  function createModel() {
    return { entries: [], byId: new Map(), seq: 0, bad: 0, partial: "", lines: 0, dropped: 0, version: 0 };
  }

  function str(v) {
    return typeof v === "string" ? v : "";
  }
  function summaryOf(name, input) {
    const i = input && typeof input === "object" ? input : {};
    for (const k of [
      "command",
      "file_path",
      "notebook_path",
      "path",
      "pattern",
      "url",
      "query",
      "description",
      "prompt",
      "task_id",
      "shell_id",
      "bash_id",
    ])
      if (typeof i[k] === "string" && i[k]) return i[k];
    for (const k in i) if (typeof i[k] === "string") return i[k];
    return "";
  }

  function addUse(m, b, ts, line) {
    const id = str(b.id).slice(0, 100);
    if (!id || m.byId.has(id)) return null;
    const name = one(b.name || "tool", 100),
      input = b.input && typeof b.input === "object" ? b.input : {},
      kind = kindOf(name);
    const e = {
      id,
      name,
      kind,
      seq: ++m.seq,
      start: ts,
      end: 0,
      state: "run",
      exit: null,
      out: "",
      outLen: 0,
      cut: false,
      cwd: one(line.cwd || "", 4096),
      side: !!line.isSidechain,
      sum: one(summaryOf(name, input)),
      path: one(str(input.file_path) || str(input.notebook_path) || (kind === "search" ? str(input.path) : ""), 4096),
      desc: one(str(input.description), 400),
      bgReq: !!input.run_in_background,
      agent: "",
      bg: null,
    };
    if (kind === "cmd") e.cmd = one(str(input.command));
    if (name === "TaskStop") e.stopId = str(input.task_id) || str(input.shell_id);
    if (name === "Read" && (input.offset || input.limit))
      e.range =
        (input.offset ? "from line " + (+input.offset || 0) : "") +
        (input.limit ? (input.offset ? ", " : "") + (+input.limit || 0) + " lines" : "");
    if (kind === "search" && input.pattern)
      e.sum =
        one(str(input.pattern)) +
        (input.path ? "  in " + one(str(input.path), 4096) : "") +
        (input.glob ? "  (" + one(str(input.glob), 200) + ")" : "");
    if (kind === "agent") e.sum = one(str(input.description) || str(input.prompt), 400);
    ownTexts(e);
    m.entries.push(e);
    m.byId.set(e.id, e);
    return e;
  }

  function resultText(c) {
    if (typeof c === "string") return c;
    if (!Array.isArray(c)) return "";
    const parts = [];
    for (const p of c) {
      if (!p || typeof p !== "object") continue;
      if (p.type === "text" && typeof p.text === "string") parts.push(p.text);
      else if (p.type === "image") parts.push("[image]");
      else if (p.type === "tool_reference") parts.push("[tool: " + str(p.tool_name) + "]");
    }
    return parts.join("\n");
  }
  function setOut(e, text, full) {
    const t = cleanOut(text);
    e.outLen = Math.max(full || 0, t.length);
    e.cut = t.length > OUT_CAP || (full || 0) > t.length;
    e.out = t.length > OUT_CAP ? t.slice(0, OUT_CAP) : t;
  }
  // A real copy. A browser engine makes a part of a text as a view into the whole, so one short name would keep the
  // megabyte it was read from in memory.
  const own = s => JSON.parse(JSON.stringify(s));
  function ownTexts(e) {
    for (const k in e) if (typeof e[k] === "string" && e[k]) e[k] = own(e[k]);
    if (e.bg) e.bg = own(e.bg);
  }
  // whole lines only, because half a secret would not be masked
  function startOf(s, max) {
    const at = s.lastIndexOf("\n", max);
    return at > 0 ? own(s.slice(0, at)) : "(This output is too old and is no longer kept here.)";
  }
  function shortenOld(m) {
    let sum = 0;
    for (let i = m.entries.length - 1; i >= 0; i--) {
      const e = m.entries[i];
      sum += e.out.length;
      if (sum <= OUT_ALL || !e.done || e.out.length <= OUT_OLD) continue;
      sum -= e.out.length;
      e.out = startOf(e.out, OUT_OLD);
      e.cut = true;
      e._o = null; // the page counted its lines
      sum += e.out.length;
    }
  }

  function addResult(m, b, ts, tur, single) {
    const id = str(b.tool_use_id).slice(0, 100);
    if (!id) return null;
    let e = m.byId.get(id);
    if (!e) {
      // its call was before the part of the file we read (first read is capped): keep the result on its own
      e = {
        id,
        name: "earlier call",
        kind: "other",
        seq: ++m.seq,
        start: 0,
        end: 0,
        state: "run",
        exit: null,
        out: "",
        outLen: 0,
        cut: false,
        cwd: "",
        side: false,
        sum: "",
        path: "",
        desc: "",
        orphan: true,
        agent: "",
        bg: null,
      };
      m.entries.push(e);
      m.byId.set(own(id), e);
    } else if (e.state !== "run" && e.state !== "bg") return null; // already finished (a line repeated after a resume)
    if (e.done) return null;
    const u = single && tur && typeof tur === "object" ? tur : null;
    let text = resultText(b.content);
    if (u && (typeof u.stdout === "string" || typeof u.stderr === "string")) {
      const so = str(u.stdout),
        se = str(u.stderr);
      if (so || se) text = so + (so && se ? "\n" : "") + se;
    }
    setOut(e, text);
    e.end = ts || 0;
    e.done = true;
    const head = typeof b.content === "string" ? b.content.slice(0, 200) : text.slice(0, 200);
    const ex = /^Exit code (-?\d+)/.exec(head);
    if (ex) e.exit = +ex[1];
    const err = b.is_error === true || /^<tool_use_error>/.test(head) || (e.exit != null && e.exit !== 0);
    e.state = err ? "err" : "ok";
    if (u) {
      if (u.interrupted === true) e.state = "stop";
      if (typeof u.returnCodeInterpretation === "string") e.note = one(u.returnCodeInterpretation, 300);
      if (typeof u.timedOutAfterMs === "number")
        e.note = "timed out after " + Math.round(u.timedOutAfterMs / 1000) + " s";
      if (typeof u.backgroundTaskId === "string" && u.backgroundTaskId) {
        e.state = "bg";
        e.done = false;
        e.end = 0;
        e.bg = { task: one(u.backgroundTaskId, 100), path: one(str(u.backgroundOutputPath), 4096) };
      }
      if (typeof u.agentId === "string" && /^[A-Za-z0-9]{1,64}$/.test(u.agentId)) e.agent = u.agentId;
      if (u.status === "async_launched") {
        e.state = "bg";
        e.done = false;
      }
      if (typeof u.taskId === "string" && e.kind === "task" && !e.bg) e.bg = { task: one(u.taskId, 100), path: "" };
    }
    if (e.name === "TaskStop" && !err && e.stopId) taskEnd(m, e.stopId, "stop", null, ts);
    if (e.state === "ok" && !err && e.exit == null && e.kind === "cmd") e.exit = 0;
    ownTexts(e);
    return e;
  }

  function addBig(m, o, ts) {
    let n = 0;
    const kb = Math.round((+o.bytes || 0) / 1024);
    for (const u of Array.isArray(o.uses) ? o.uses : []) {
      const e = addUse(m, { id: u.id, name: u.name, input: { file_path: str(o.file_path) } }, ts, o);
      if (e) {
        e.big = kb;
        n++;
      }
    }
    const rs = Array.isArray(o.results) ? o.results : [];
    for (const id of rs) {
      const e = addResult(m, { tool_use_id: id, is_error: o.is_error === true, content: str(o.text) }, ts, null, false);
      if (e) {
        e.cut = true;
        e.outLen = Math.max(e.outLen, +o.bytes || 0);
        e.big = kb;
        n++;
      }
    }
    return n;
  }

  // "a background command ended", in Claude Code's own message (queue entry, user text or attachment), never inside a tool's output
  function taskEnded(m, o, ts) {
    const c = o.message && o.message.content,
      a = o.attachment,
      t =
        typeof o.content === "string"
          ? o.content
          : typeof c === "string"
            ? c
            : Array.isArray(c)
              ? c
                  .filter(b => b && b.type === "text")
                  .map(b => str(b.text))
                  .join("\n")
              : a
                ? typeof a.prompt === "string"
                  ? a.prompt
                  : Array.isArray(a.prompt)
                    ? a.prompt.map(b => str(b && b.text)).join("\n")
                    : ""
                : "";
    let n = 0;
    const R = /<task-notification>\s*<task-id>([\w-]{1,100})<\/task-id>([\s\S]{0,4000}?)<\/task-notification>/g;
    let x;
    while ((x = R.exec(t))) {
      const st = (/<status>(\w+)<\/status>/.exec(x[2]) || [])[1],
        ex = /exit code (-?\d+)/.exec(x[2]);
      if (!st) continue;
      if (taskEnd(m, x[1], st === "completed" ? "ok" : st === "failed" ? "err" : "stop", ex ? +ex[1] : null, ts)) n++;
    }
    return n;
  }
  function taskEnd(m, task, state, exit, ts) {
    for (let i = m.entries.length - 1; i >= 0; i--) {
      const e = m.entries[i];
      if (!e.bg || e.bg.task !== task || e.kind !== "cmd") continue;
      if (e.done) return false;
      e.done = true;
      e.end = ts;
      e.exit = exit;
      e.state = exit ? "err" : state;
      return true;
    }
    return false;
  }

  // Feed text read from the transcript. Complete lines are parsed; an unterminated last line is kept for the next call.
  function ingest(m, text) {
    let s = m.partial + String(text || "");
    const nl = s.lastIndexOf("\n");
    if (nl < 0) {
      m.partial = s.length > PARTIAL_CAP ? "" : s;
      return 0;
    }
    m.partial = s.length - nl - 1 > PARTIAL_CAP ? "" : own(s.slice(nl + 1));
    s = s.slice(0, nl);
    let changed = 0;
    for (const line of s.split("\n")) {
      if (!line || line.length < 2) continue;
      let o;
      try {
        o = JSON.parse(line);
      } catch (x) {
        m.bad++;
        continue;
      }
      if (!o || typeof o !== "object") {
        m.bad++;
        continue;
      }
      m.lines++;
      const ts = Date.parse(o.timestamp) || 0;
      if (o.type !== "assistant" && line.includes("<task-notification>")) {
        if (taskEnded(m, o, ts)) {
          changed++;
          continue;
        }
      }
      if (o.type === "chilli-big") {
        changed += addBig(m, o, ts);
        continue;
      }
      if (o.type !== "user" && o.type !== "assistant") continue; // api-request-* lines repeat blocks already logged
      const c = o.message && o.message.content;
      if (!Array.isArray(c)) continue;
      const nres = c.filter(b => b && b.type === "tool_result").length;
      for (const b of c) {
        if (!b || typeof b !== "object") continue;
        if (b.type === "tool_use" && o.type === "assistant") {
          if (addUse(m, b, ts, o)) changed++;
        } else if (b.type === "tool_result" && o.type === "user") {
          if (addResult(m, b, ts, o.toolUseResult, nres === 1)) changed++;
        }
      }
    }
    if (m.entries.length > MAX_ENTRIES) {
      const drop = m.entries.length - MAX_ENTRIES;
      for (const e of m.entries.splice(0, drop)) m.byId.delete(e.id);
      m.dropped += drop;
    }
    if (changed) {
      shortenOld(m);
      m.version++;
    }
    return changed;
  }

  // The call Claude is most likely waiting on approval for: the newest one that has no result yet (not a background one).
  function pendingCall(m) {
    for (let i = m.entries.length - 1; i >= 0; i--) {
      const e = m.entries[i];
      if (e.state === "run" && !e.orphan) return e;
      if (e.done) return null;
    }
    return null;
  }

  const searchText = e => e.name + "\n" + (e.cmd || e.sum) + "\n" + e.path + "\n" + e.desc + "\n" + e.out;
  // filter: {q, kinds:Set|null, errors:bool, commands:bool, reveal:bool}
  function matches(e, f) {
    if (!f) return true;
    if (f.commands && e.kind !== "cmd") return false;
    if (f.errors && e.state !== "err") return false;
    if (f.kinds && f.kinds.size && !f.kinds.has(e.kind)) return false;
    const q = (f.q || "").trim().toLowerCase();
    if (!q) return true;
    const text = searchText(e);
    // masking is slow, so first see whether the text can match at all
    if (f.reveal || !q.includes(MASK[0])) {
      const found = text.toLowerCase().includes(q);
      if (f.reveal || !found) return found;
    }
    return redact(text).toLowerCase().includes(q);
  }

  // Variable-height virtual list: which entries to put in the DOM. heights[i] = measured or estimated height.
  function windowRange(heights, scrollTop, viewH, over) {
    const n = heights.length;
    if (!n) return { start: 0, end: 0, top: 0, bottom: 0, total: 0 };
    over = over == null ? 400 : over;
    let y = 0,
      start = -1,
      end = n,
      top = 0;
    const lo = Math.max(0, scrollTop - over),
      hi = scrollTop + viewH + over;
    for (let i = 0; i < n; i++) {
      const h = heights[i];
      if (start < 0 && y + h > lo) {
        start = i;
        top = y;
      }
      if (start >= 0 && y >= hi) {
        end = i;
        break;
      }
      y += h;
    }
    if (start < 0) {
      start = n;
      top = y;
    }
    let total = y;
    for (let i = end; i < n; i++) total += heights[i];
    let used = top;
    for (let i = start; i < end; i++) used += heights[i];
    return { start, end, top, bottom: total - used, total };
  }

  function fmtDur(ms) {
    if (!(ms >= 0)) return "";
    if (ms < 1000) return (ms / 1000).toFixed(1) + " s";
    const s = ms / 1000;
    if (s < 60) return (s < 10 ? s.toFixed(1) : Math.round(s)) + " s";
    const mm = Math.floor(s / 60),
      ss = Math.floor(s % 60);
    if (mm < 60) return mm + " m " + String(ss).padStart(2, "0") + " s";
    return Math.floor(mm / 60) + " h " + String(mm % 60).padStart(2, "0") + " m";
  }

  const api = {
    createModel,
    ingest,
    cleanOut,
    redact,
    matches,
    windowRange,
    fmtDur,
    kindOf,
    summaryOf,
    pendingCall,
    MAX_ENTRIES,
    OUT_CAP,
    OUT_ALL,
  };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  else root.ActivityModel = api;
})(typeof window !== "undefined" ? window : this);
