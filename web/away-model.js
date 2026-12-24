// "While you were away", the rules: from the tool calls of a session (activity-model.js) and the changed files of its folder
// (app/AwayFacts.cs) to a list of files, commands, errors and the state of the tests. What the agent says about its work is
// never read: "passed" needs a known test command whose own exit code is 0; anything else is "failed" with evidence, or
// "unknown" with the reason. No DOM, so tests/test-away.js runs it under node.
(function (root) {
  "use strict";
  const MAX_FILES = 300,
    MAX_CMDS = 200;

  /* ---------- shell line -> list of commands ---------- */
  // Removes here-documents and PowerShell here-strings: their text is data, not commands.
  function dropHere(s) {
    s = s.replace(/@(['"])[ \t]*\r?\n[\s\S]*?\n\1@/g, "''");
    const L = s.split(/\r?\n/),
      out = [];
    let end = null;
    for (const l of L) {
      if (end !== null) {
        if (l.trim() === end) end = null;
        continue;
      }
      out.push(l);
      const m = /<<-?\s*(['"]?)([A-Za-z_]\w*)\1/.exec(l);
      if (m) end = m[2];
    }
    return out.join("\n");
  }
  // Splits a command line into segments, each with the operator that follows it. Returns null when a quote never closes.
  // ps: the line is PowerShell.
  function split(cmd, ps) {
    const s = dropHere(String(cmd || "")),
      segs = [];
    let words = [],
      w = "",
      has = false,
      q = "";
    const endW = () => {
      if (has) words.push(w);
      w = "";
      has = false;
    };
    const endS = op => {
      endW();
      if (words.length) segs.push({ words, op });
      else if (segs.length && op && op !== "\n") segs[segs.length - 1].op = op;
      words = [];
    };
    for (let i = 0; i < s.length; i++) {
      const c = s[i],
        n = s[i + 1];
      if (q) {
        if (c === q) q = "";
        else if (q === '"' && c === (ps ? "`" : "\\") && n !== undefined) {
          w += n;
          i++;
        } else w += c;
        continue;
      }
      if (c === "'" || c === '"') {
        q = c;
        has = true;
        continue;
      }
      if (c === (ps ? "`" : "\\") && (n === "\n" || n === "\r")) {
        i += n === "\r" && s[i + 2] === "\n" ? 2 : 1;
        continue;
      }
      if (!ps && c === "\\" && n !== undefined && /[\s"'\\$&|;<>()]/.test(n)) {
        w += n;
        has = true;
        i++;
        continue;
      }
      if (c === "#" && !has) {
        while (i < s.length && s[i] !== "\n") i++;
        i--;
        continue;
      }
      if (c === "&" && n === "&") {
        endS("&&");
        i++;
        continue;
      }
      if (c === "|" && n === "|") {
        endS("||");
        i++;
        continue;
      }
      if (c === "|") {
        endS("|");
        if (n === "&") i++;
        continue;
      }
      if (c === ";") {
        endS(";");
        continue;
      }
      if (c === "\n") {
        endS("\n");
        continue;
      }
      if (c === "&") {
        if (s[i - 1] === ">" || n === ">" || s[i - 1] === "<") {
          w += c;
          has = true;
          continue;
        }
        if (ps && !has && !words.length) continue; // the call operator of PowerShell: & tool
        endS("&");
        continue;
      }
      if (/\s/.test(c)) {
        endW();
        continue;
      }
      w += c;
      has = true;
    }
    if (q) return null;
    endS("");
    return segs;
  }

  /* ---------- is this command a test run? ---------- */
  const base = w =>
    String(w || "")
      .replace(/\\/g, "/")
      .split("/")
      .pop()
      .toLowerCase()
      .replace(/\.(exe|cmd|bat)$/, "");
  const TESTNAME = /^(tests?|e2e|spec|unit|integration|check-?tests?)([:_-].*)?$|[:_-](tests?|e2e)$/i;
  const NOTRUN =
    /^(--version|--help|-h|--list|--listtests|--list-tests|--collect-only|--co|--no-run|--showconfig|--init|--clearcache|--watch|--watchall|-t:list)$/i;
  const SCRIPT =
    /(^|[\\/])(run[-_]?)?tests?([-_.][^\\/]*)?\.(m?[jt]s|cjs|py|ps1|sh|bat|cmd|rb|php)$|[-_.](tests?|spec)\.(m?[jt]s|cjs|py|ps1|sh|bat|cmd|rb|php)$/i;
  const KEYWORDS = new Set(["do", "then", "else", "if", "while", "until", "!", "(", "{", "time"]);
  // -> {runner} or null. wrap = a keyword in front (loop, condition, negation): its exit code is not the tests' own
  function testOf(words0) {
    let w = words0.slice(),
      wrap = false;
    for (;;) {
      if (!w.length) return null;
      const h = w[0];
      if (KEYWORDS.has(h)) {
        if (h !== "time") wrap = true;
        w.shift();
        continue;
      }
      if (/^[({]/.test(h) && h.length > 1) {
        wrap = true;
        w = w.map(x => x.replace(/[)}]+$/, ""));
        w[0] = w[0].replace(/^[({]+/, "");
        w = w.filter(Boolean);
        continue;
      }
      if (/^[A-Za-z_]\w*=/.test(h) || /^\$env:\w+=/i.test(h)) {
        w.shift();
        continue;
      }
      const b = base(h);
      if (["env", "cross-env", "sudo", "command", "nice", "winpty", "dotenv", "call"].includes(b)) {
        w.shift();
        while (w[0] && /^-/.test(w[0])) w.shift();
        continue;
      }
      if (b === "timeout") {
        w.shift();
        while (w[0] && (/^-/.test(w[0]) || /^\d+[smh]?$/.test(w[0]))) w.shift();
        continue;
      }
      if (["npx", "bunx", "pnpx", "uvx"].includes(b)) {
        w.shift();
        while (w[0] && /^-/.test(w[0])) w.shift();
        continue;
      }
      if (
        (["uv", "poetry", "pipenv", "hatch", "rye", "pdm"].includes(b) && w[1] === "run") ||
        (["pnpm", "yarn", "npm"].includes(b) && w[1] === "exec") ||
        (b === "bundle" && w[1] === "exec")
      ) {
        w = w.slice(2);
        while (w[0] && /^-/.test(w[0])) w.shift();
        continue;
      }
      break;
    }
    const args = w.slice(1);
    if (args.some(a => NOTRUN.test(a.split("=")[0]))) return null;
    const b = base(w[0]),
      pos = args.filter(a => !/^-/.test(a)),
      R = r => ({ runner: r, wrap });
    if (["npm", "pnpm", "yarn", "bun"].includes(b)) {
      let p = pos.slice();
      if (p[0] === "workspace") p = p.slice(2);
      if (p[0] === "run" || p[0] === "run-script") p.shift();
      if (b === "npm" && ["t", "tst"].includes(p[0])) return R("npm test");
      if (/watch/i.test(p[0] || "")) return null;
      if (p[0] && TESTNAME.test(p[0]) && (p[0] === "test" || pos[0] !== p[0] || b !== "npm"))
        return R(b + " " + (p[0] === "test" ? "test" : "run " + p[0]));
      return b !== "npm" && /^(vitest|jest|mocha|ava)$/.test(p[0] || "") ? R(p[0]) : null;
    }
    if (
      [
        "jest",
        "vitest",
        "mocha",
        "ava",
        "tap",
        "pytest",
        "py.test",
        "tox",
        "nox",
        "phpunit",
        "pest",
        "rspec",
        "ctest",
        "nextest",
        "behave",
      ].includes(b)
    ) {
      if (b === "vitest" && /^(watch|list|init|bench)$/.test(pos[0] || "")) return null;
      return R(b);
    }
    if ((b === "playwright" || b === "cypress") && pos[0] === (b === "cypress" ? "run" : "test")) return R(b);
    if (/^(python[\d.]*|py)$/.test(b)) {
      const i = args.indexOf("-m");
      if (i >= 0) return /^(pytest|unittest|nose2|tox)$/.test(args[i + 1] || "") ? R(args[i + 1]) : null;
      if (args[0] === "manage.py" && args[1] === "test") return R("django test");
      return args[0] && SCRIPT.test(args[0]) ? R("script") : null;
    }
    if (b === "node" || b === "tsx" || b === "deno" || b === "ts-node") {
      if (b === "node" && args.includes("--test")) return R("node --test");
      if (b === "deno") return pos[0] === "test" ? R("deno test") : null;
      const f = pos[0];
      return f && SCRIPT.test(f) ? R("script") : null;
    }
    if (b === "cargo") {
      const p = pos.filter(a => !/^\+/.test(a));
      return p[0] === "test" || p[0] === "t" || p[0] === "nextest" ? R("cargo test") : null;
    }
    if (["go", "dotnet", "swift", "flutter", "dart", "mix", "rails", "zig", "bazel", "sbt", "lein"].includes(b))
      return pos[0] === "test" || (b === "zig" && pos[1] === "test") ? R(b + " test") : null;
    if (/^(gradle|gradlew|mvn|mvnw)$/.test(b))
      return pos.some(a => /(^|:)(test|check|verify|connectedCheck)$/i.test(a))
        ? R(b.replace("w", "") === "mvn" ? "mvn test" : "gradle test")
        : null;
    if (["make", "just", "task", "rake", "nmake", "composer", "turbo", "nx"].includes(b)) {
      const p = pos[0] === "run" ? pos.slice(1) : pos;
      return p.some(a => TESTNAME.test(a)) ? R(b + " test") : null;
    }
    if (b === "invoke-pester") return R("pester");
    if (["bash", "sh", "zsh"].includes(b)) return pos[0] && SCRIPT.test(pos[0]) ? R("script") : null;
    if (b === "powershell" || b === "pwsh") {
      const i = args.findIndex(a => /^-f(ile)?$/i.test(a));
      const f = i >= 0 ? args[i + 1] : null;
      return f && SCRIPT.test(f) ? R("script") : null;
    }
    return SCRIPT.test(w[0]) ? R("script") : null;
  }

  // The test runs in one command line: null, or {runner, name, exit:"own"|"chain"|"hidden", why}
  //  own    = the line's exit code is the tests' exit code
  //  chain  = "cd x && npm test && build": 0 means the tests passed, another code may come from a neighbour
  //  hidden = a pipe, ";", "||", "&", loop ... decides the exit code
  function analyse(cmd, ps) {
    const segs = split(cmd, ps);
    if (!segs || !segs.length) return null;
    // bash -c "npm test" / cmd /c npm test: look inside
    if (segs.length === 1) {
      const w = segs[0].words,
        b = base(w[0]);
      let inner = null;
      if (["bash", "sh", "zsh"].includes(b)) {
        const i = w.findIndex(x => /^-\w*c$/.test(x));
        if (i > 0) inner = w[i + 1];
      } else if (b === "cmd" && /^\/[ck]$/i.test(w[1] || "")) inner = w.slice(2).join(" ");
      else if (b === "powershell" || b === "pwsh") {
        const i = w.findIndex(x => /^-c(ommand)?$/i.test(x));
        if (i > 0) inner = w.slice(i + 1).join(" ");
      }
      if (inner && inner !== cmd) return analyse(inner, /^p/.test(b));
    }
    const hits = [];
    segs.forEach((s, i) => {
      const t = testOf(s.words);
      if (t) hits.push({ i, t });
    });
    if (!hits.length) return null;
    const pipefail = !ps && segs.some(s => s.words[0] === "set" && s.words.includes("pipefail"));
    const last = hits[hits.length - 1],
      h = last.i;
    let exit = "own",
      why = "";
    const after = segs
        .slice(h)
        .map(s => s.op)
        .slice(0, -1),
      tail = segs[segs.length - 1].op;
    const only = (ops, set) => ops.every(o => set.includes(o));
    if (hits.some(x => x.t.wrap) || tail === "&") {
      exit = "hidden";
      why = "the tests ran inside another command";
    } else {
      let seq = segs.slice(hits[0].i, -1).map(s => s.op);
      if (pipefail) seq = seq.map(o => (o === "|" ? "&&" : o));
      if (!only(seq, ["&&"])) {
        exit = "hidden";
        const b = seq.find(o => o !== "&&");
        why =
          b === "|"
            ? 'the output was piped into "' + base(segs[segs.length - 1].words[0]) + '", which hides the real exit code'
            : "another command ran after the tests, which hides the real exit code";
      } else if (segs.length > 1 && (after.length || (segs[h - 1] && segs[h - 1].op === "&&") || hits.length > 1))
        exit = "chain";
    }
    return { runner: last.t.runner, exit, why, name: segs[h].words.join(" ") };
  }

  /* ---------- what the output shows (counts printed by known runners) ---------- */
  // {fail:n|true, pass:n|true, none:true}. Used to prove a FAILURE or to explain an unknown; never enough for "passed".
  function counts(out) {
    const r = { fail: 0, pass: 0, none: false };
    if (!out) return r;
    const n = x => +String(x).replace(/,/g, "");
    let m;
    const add = (k, v) => {
      r[k] += n(v);
    };
    for (const l0 of String(out).split("\n")) {
      const l = l0.trim();
      if (!l || l.length > 400) continue;
      if ((m = /^Tests:?\s+(.*\d+ (?:passed|failed).*)$/.exec(l))) {
        const f = /(\d+) failed/.exec(m[1]),
          p = /(\d+) passed/.exec(m[1]);
        if (f) add("fail", f[1]);
        if (p) add("pass", p[1]);
      } else if (/^=*\s*(?:\d+ [a-z]+, )*\d+ (?:passed|failed|errors?)\b.* in [\d.:]+\s*(?:s|\()/.test(l)) {
        const f = /(\d+) failed/.exec(l),
          p = /(\d+) passed/.exec(l),
          e = /(\d+) errors?/.exec(l);
        if (f) add("fail", f[1]);
        if (e) add("fail", e[1]);
        if (p) add("pass", p[1]);
      } else if ((m = /^test result: (ok|FAILED)\. (\d+) passed; (\d+) failed/.exec(l))) {
        add("pass", m[2]);
        add("fail", m[3]);
      } else if (/^(?:--- FAIL: |FAIL\t|FAIL$)/.test(l0)) r.fail = r.fail || 1;
      else if (/^ok\s+\S+\s+(?:[\d.]+s|\(cached\))/.test(l) && !/no tests to run/.test(l)) r.pass++;
      else if ((m = /^(?:Passed|Failed)!\s+-\s+Failed:\s*(\d+), Passed:\s*(\d+)/.exec(l))) {
        add("fail", m[1]);
        add("pass", m[2]);
      } else if ((m = /^(\d+) (passing|failing)\b/.exec(l))) add(m[2] === "passing" ? "pass" : "fail", m[1]);
      else if ((m = /^(?:#|\u2139) (pass|fail) (\d+)$/.exec(l))) add(m[1], m[2]);
      else if ((m = /^(\d+) (passed|failed)(?: \([\d.]+m?s?\))?$/.exec(l)))
        add(m[2] === "passed" ? "pass" : "fail", m[1]);
      else if ((m = /^(\d+)\/(\d+) passed$/.exec(l))) {
        add("pass", m[1]);
        if (+m[2] > +m[1]) add("fail", +m[2] - +m[1]);
      } else if ((m = /^FAILED \((.*)\)$/.exec(l))) {
        let k = 0;
        for (const x of m[1].matchAll(/(?:failures|errors)=(\d+)/g)) k += +x[1];
        r.fail += k || 1;
      } else if ((m = /^(\d+) examples?, (\d+) failures?/.exec(l))) {
        r.pass += Math.max(0, +m[1] - +m[2]);
        add("fail", m[2]);
      } else if ((m = /^(?:\[\w+\]\s*)?Tests run: (\d+), Failures: (\d+)(?:, Errors: (\d+))?/.exec(l))) {
        if (!/Time elapsed/.test(l)) {
          const f = +m[2] + (+m[3] || 0);
          r.pass += Math.max(0, +m[1] - f);
          r.fail += f;
        }
      } else if ((m = /^OK \((\d+) tests?/.exec(l))) add("pass", m[1]);
      if (
        /^(?:No tests? (?:found|files? found|ran)|collected 0 items|Ran 0 tests|no tests ran|running 0 tests|No test is available)/i.test(
          l,
        ) ||
        /\[no test files\]|no tests to run/.test(l) ||
        /\bno tests ran in\b/.test(l)
      )
        r.none = true;
    }
    return r;
  }

  /* ---------- one finished (or not) test call -> result ---------- */
  function resultOf(e, a) {
    const c = counts(e.out);
    const shown = c.fail
      ? c.fail + " failed" + (c.pass ? ", " + c.pass + " passed" : "")
      : c.pass
        ? c.pass + " passed"
        : "";
    const U = why => ({ state: "unknown", why, shown });
    if (e.state === "bg") return U("it runs in the background, Chilli did not see how it ended");
    if (e.state === "run") return { state: "running", why: "no result has been recorded yet", shown: "" };
    if (e.state === "stop") return U("it was stopped before it finished");
    if (e.note && /timed out/.test(e.note)) return U("it " + e.note);
    if (c.fail) return { state: "failed", why: "", shown }; // the runner printed failures (whatever the exit code)
    if (e.state === "err") {
      if (e.exit == null) return U("the command could not run or was refused");
      if (
        e.exit === 127 ||
        e.exit === 9009 ||
        /command not found|is not recognized as/i.test((e.out || "").slice(0, 2000))
      )
        return U("the test command was not found");
      if (a.exit === "own") return { state: "failed", why: "exit code " + e.exit, shown };
      return U(
        a.exit === "chain" ? "one of the joined commands failed (exit code " + e.exit + "), not clear which" : a.why,
      );
    }
    if (e.big) return U("the output was too long to read in full"); // a shortened record may have lost its error mark
    if (a.exit === "hidden") return U(a.why);
    if (e.exit !== 0 || e.note) return U("no exit code was recorded");
    if (c.none && !c.pass) return U("the command ran, but it found no tests");
    return { state: "passed", why: "exit code 0", shown };
  }

  /* ---------- commands worth showing ---------- */
  const QUIET =
    /^(ls|dir|cd|pwd|cat|head|tail|less|more|grep|rg|egrep|fgrep|find|fd|echo|printf|wc|sort|uniq|tree|which|where|type|file|stat|du|df|date|whoami|sleep|true|test|\[|export|set|source|sed|awk|cut|tr|jq|diff|ps|env|printenv|write-host|write-output|get-\w+|select-\w+|where-object|foreach-object|test-path|set-location|start-sleep|measure-object|format-\w+|out-string|resolve-path|join-path|sort-object|convertfrom-json|exit|for|if|done|fi|do|then)$/i;
  const GITQUIET =
    /^(status|diff|log|show|branch|remote|rev-parse|ls-files|blame|describe|config|fetch|stash|worktree|grep|cat-file|reflog)$/;
  function important(cmd, ps) {
    const segs = split(cmd, ps);
    if (!segs) return true;
    return segs.some(s => {
      const w = s.words.filter(x => !/^[A-Za-z_]\w*=/.test(x));
      if (!w.length || /^[$(){}]/.test(w[0])) return false;
      const b = base(w[0]);
      if (b === "sed" && w.some(x => /^-\w*i/.test(x))) return true;
      if (b === "git") {
        let a = w.slice(1);
        while (a[0] && /^-/.test(a[0])) a = a.slice(/^-[cC]$/.test(a[0]) ? 2 : 1);
        if (a[0] === "stash" && !/^(list|show)$/.test(a[1] || "")) return true;
        if (a[0] === "worktree" && a[1] !== "list") return true;
        if (a[0] === "branch" && a.some(x => /^-(d|D|-delete)/.test(x))) return true;
        return !GITQUIET.test(a[0] || "status");
      }
      return !QUIET.test(b);
    });
  }

  /* ---------- the summary ---------- */
  const Os = typeof module !== "undefined" && module.exports ? require("./os.js") : root.Os;
  const low = p => Os.native(String(p || "")).toLowerCase();
  const isAbs = p => (Os.mac ? /^\// : /^[A-Za-z]:[\\/]/).test(p);
  const EDIT = new Set(["Edit", "Write", "MultiEdit", "NotebookEdit"]);
  /* o: {entries, since, session:"ok"|"none"|"stale", partial, folder:{ok,cut,files:[{path,s:"M|A|D",at}]}, gone:Set(lower paths)}
   Times are ms. session = how the transcript was found; only "ok" can say anything about commands and tests. */
  function summarise(o) {
    const since = +o.since || 0,
      read = o.session === "ok",
      ent = read ? (o.entries || []).slice() : [],
      folder = o.folder || { ok: false, files: [] };
    ent.sort((a, b) => (a.start || a.end || 0) - (b.start || b.end || 0));
    const gone = o.gone || new Set(),
      files = new Map(),
      edits = [];
    for (const e of ent) {
      if (!EDIT.has(e.name) || e.state !== "ok" || !e.path) continue;
      const full = isAbs(e.path)
        ? Os.native(e.path)
        : e.cwd
          ? e.cwd.replace(/[\\/]+$/, "") + Os.native("/" + e.path)
          : "";
      if (!full) continue;
      const at = e.end || e.start,
        k = low(full);
      edits.push({ k, full, at });
      if (at <= since) continue;
      const made = e.name === "Write" && /^File created/.test(e.out || ""),
        f = files.get(k);
      if (f) f.at = at;
      else files.set(k, { path: full, what: made ? "created" : "edited", at, by: "session" });
    }
    for (const f of files.values()) if (gone.has(low(f.path))) f.what = "deleted";
    for (const f of folder.files || []) {
      const k = low(f.path);
      const have = files.get(k);
      if (have) {
        if (f.s === "D") have.what = "deleted";
        else if (f.at > have.at) have.at = f.at;
        continue;
      }
      if (!(f.at > since)) continue;
      files.set(k, {
        path: f.path,
        what: f.s === "D" ? "deleted" : f.s === "A" ? "created" : "edited",
        at: f.at,
        by: "folder",
      });
    }
    const list = [...files.values()].sort((a, b) => (a.by === b.by ? 0 : a.by === "session" ? -1 : 1) || b.at - a.at);

    const cmds = [],
      errors = [],
      tests = [];
    let other = 0;
    for (const e of ent) {
      if (e.kind !== "cmd" || !e.cmd) continue;
      const ps = e.name === "PowerShell",
        t = analyse(e.cmd, ps),
        fresh = (e.end || e.start) > since || e.start > since;
      if (t) tests.push({ e, a: t, r: resultOf(e, t), fresh });
      if (!fresh) continue;
      if (!t) {
        if (important(e.cmd, ps)) cmds.push({ text: e.cmd, at: e.end || e.start, state: e.state, exit: e.exit });
        else other++;
      }
      if (e.state === "err" && !t) errors.push({ text: e.cmd, at: e.end, msg: firstError(e.out), key: e.cmd });
      else if (e.state === "ok") {
        // the same command worked later: its error is no longer news
        for (let i = errors.length - 1; i >= 0; i--) if (errors[i].key === e.cmd) errors.splice(i, 1);
      }
    }
    return {
      files: list.slice(0, MAX_FILES),
      fileCount: list.length,
      filesCut: !!folder.cut || list.length > MAX_FILES,
      folderOk: !!folder.ok,
      askGit: !!folder.ask,
      commits: +folder.commits || 0,
      cmds: cmds.slice(-MAX_CMDS).reverse(),
      otherCmds: other,
      errors: errors.slice(-MAX_CMDS).reverse(),
      test: proof(tests, edits, folder, o, read, list),
      session: o.session,
      partial: !!o.partial,
    };
  }

  // Not cut short for the card: a secret cut in half is no longer recognised. away.js masks it first, then cuts.
  function firstError(out) {
    const L = String(out || "")
      .split("\n")
      .map(x => x.trim())
      .filter(x => x && !/^Exit code -?\d+$/.test(x));
    return (L.find(x => /error|fail|not found|denied|cannot|fatal|refused|exception/i.test(x)) || L[0] || "").slice(
      0,
      8192,
    );
  }

  function proof(tests, edits, folder, o, read, list) {
    const P = {
      state: "none",
      cmd: "",
      at: 0,
      why: "",
      shown: "",
      after: [],
      afterCut: false,
      checked: !!folder.ok,
      fresh: false,
      failedBefore: null,
    };
    if (!read) {
      P.state = "unseen";
      P.why =
        o.session === "stale"
          ? "Chilli could not find this session's current record"
          : "Chilli can only see the files here, not the commands";
      return P;
    }
    if (!tests.length) {
      P.why = o.partial ? "in the part of the session Chilli read" : "";
      P.changed = list.length;
      return P;
    }
    const last = tests[tests.length - 1];
    P.state = last.r.state;
    P.why = last.r.why;
    P.shown = last.r.shown;
    P.cmd = last.a.name;
    P.line = last.e.cmd;
    P.at = last.e.end || last.e.start;
    P.fresh = last.fresh;
    // an edit of the agent counts as later when it came after the start of the run; a file on disk only when it came after the
    // end, because the run itself may write reports
    const t0 = last.e.start || last.e.end,
      t1 = last.e.end || last.e.start,
      after = new Map();
    for (const x of edits) if (x.at > t0) after.set(x.k, { path: x.full, at: x.at });
    for (const f of folder.files || [])
      if (f.at > t1 && !after.has(low(f.path))) after.set(low(f.path), { path: f.path, at: f.at });
    P.after = [...after.values()].sort((a, b) => b.at - a.at);
    P.afterCut = !!folder.cut;
    // another test command that failed and was never run again
    const latest = new Map();
    for (const t of tests) latest.set(t.a.name, t);
    for (const t of latest.values())
      if (t !== last && t.r.state === "failed") P.failedBefore = { cmd: t.a.name, at: t.e.end || t.e.start };
    return P;
  }

  // is there anything to tell the user about?
  const worth = s => !!(s && (s.fileCount || s.cmds.length || s.errors.length || s.commits || s.test.fresh));

  /* ---------- plain words ---------- */
  const nf = (n, w) => n + " " + w + (n === 1 ? "" : "s");
  // {tone:"ok"|"warn"|"bad"|"mute", head, sub}; clock(ms) gives the time as text
  function testWords(t, clock) {
    const when = t.at ? clock(t.at) : "",
      n = t.after.length,
      ch = n ? (t.afterCut ? "At least " : "") + nf(n, "file") + " changed after that" : "";
    const note = t.failedBefore ? " An earlier test run failed and was not repeated: " + t.failedBefore.cmd : "";
    const cap = s => (s ? s[0].toUpperCase() + s.slice(1) : s);
    if (t.state === "passed")
      return {
        tone: n || t.failedBefore ? "warn" : "ok",
        head: n ? "Tests passed at " + when + ", but files changed after that" : "Tests passed at " + when,
        sub:
          (n
            ? ch.replace(" after that", "") + ". Run the tests again to be sure."
            : t.checked
              ? "No file changes seen after the run."
              : "Chilli could not check the folder for later changes.") + note,
      };
    if (t.state === "failed")
      return {
        tone: "bad",
        head: "Tests failed at " + when,
        sub: [t.shown || cap(t.why), n ? ch + ", tests not run again" : ""].filter(Boolean).join(". ") + "." + note,
      };
    if (t.state === "running") return { tone: "mute", head: "Tests started at " + when + ", no result yet", sub: "" };
    if (t.state === "unknown")
      return {
        tone: "warn",
        head: "Test result unknown",
        sub:
          "Ran at " +
          when +
          ", but " +
          t.why +
          "." +
          (t.shown ? " The output shows: " + t.shown + "." : "") +
          (n ? " " + ch + "." : "") +
          note,
      };
    if (t.state === "unseen") return { tone: "mute", head: "Tests: unknown", sub: t.why + "." };
    return {
      tone: t.changed ? "warn" : "mute",
      head: "No test run seen" + (t.why ? " " + t.why : ""),
      sub: t.changed ? "Files changed, but Chilli saw no test command." : "",
    };
  }

  const api = { split, testOf, analyse, counts, resultOf, important, summarise, testWords, worth, nf };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  else root.AwayModel = api;
})(typeof window !== "undefined" ? window : this);
