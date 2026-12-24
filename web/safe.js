// Small checks for text that is not trusted: titles, folders, links, the clipboard. No DOM, tested by tests/test-safe.js.
(function (root) {
  "use strict";
  const Os = typeof module !== "undefined" && module.exports ? require("./os.js") : root.Os;
  const INVIS = /[\u061C\u200B-\u200F\u2028-\u202E\u2060-\u2069\uFEFF]|\uDB40[\uDC00-\uDC7F]/g; // right-to-left marks, zero-width and tag characters
  const CTRL = /[\x00-\x1f\x7f-\x9f]/g;
  // A folder that a program reports or that was saved is used only when it is a plain local path. Refused, never repaired, because a
  // repaired path would point somewhere else: network and device paths, relative ones, a second colon (streams), wildcards, quotes,
  // control and hidden characters, over 4096 characters. The same rule as SafePath.IsLocalDrivePath in app/Safe.cs.
  // Mac: a full path, not in /net or /Network, where macOS mounts network folders by itself.
  const macTop = p => {
    const o = [];
    // the first folder, once . and .. are worked out
    for (const x of p.split("/")) {
      if (!x || x === ".") continue;
      if (x === "..") o.pop();
      else o.push(x);
    }
    return (o[0] || "").toLowerCase();
  };
  function macPath(p) {
    if (p.length < 1 || p.length > 4096 || p[0] !== "/" || p[1] === "/" || /["\\]/.test(p)) return false;
    CTRL.lastIndex = 0;
    INVIS.lastIndex = 0;
    return !CTRL.test(p) && !INVIS.test(p) && !/^(?:net|network)$/.test(macTop(p));
  }
  function isLocalDrivePath(p) {
    if (Os.mac) return typeof p === "string" && macPath(p);
    if (typeof p !== "string" || p.length < 3 || p.length > 4096) return false;
    if (!/^[A-Za-z]:[\\/]/.test(p)) return false;
    const rest = p.slice(2);
    if (/[:"<>|?*]/.test(rest)) return false;
    CTRL.lastIndex = 0;
    if (CTRL.test(rest)) return false;
    INVIS.lastIndex = 0;
    if (INVIS.test(rest)) return false;
    return true;
  }
  // A file to read, save or open: also no device name in any part (CON, NUL.txt, COM1) and no part that ends in a dot or space.
  // The same rule as SafePath.IsPlainFilePath in app/Safe.cs.
  function isPlainFilePath(p) {
    if (!isLocalDrivePath(p)) return false;
    if (Os.mac) return macTop(p) !== "dev";
    for (const part of p.slice(3).split(/[\\/]/)) {
      if (!part) continue;
      if (/[. ]$/.test(part)) {
        if (part !== "." && part !== "..") return false;
        continue;
      }
      const b = part.split(".")[0].replace(/ +$/, "").toUpperCase();
      if (/^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|CLOCK\$)$/.test(b) || /^(COM|LPT)[0-9\u00B9\u00B2\u00B3]$/.test(b))
        return false;
    }
    return true;
  }
  // Text to show: no control or hidden characters, and not too long. Cut before and after, so that a huge text is never searched whole.
  function cleanText(s, max) {
    max = max || 256;
    s = String(s == null ? "" : s).slice(0, max * 4);
    return s.replace(CTRL, " ").replace(INVIS, "").slice(0, max);
  }
  // Text for a terminal: ESC and other control characters could end the paste early or press keys. Tab and line breaks stay.
  function pasteClean(s) {
    return String(s == null ? "" : s)
      .replace(/\r\n?/g, "\n")
      .replace(/[\x00-\x08\x0b-\x1f\x7f-\x9f]/g, "");
  }
  // Ask when the text would run commands by itself: it has a line break and the program has no bracketed paste (cmd.exe and Windows
  // PowerShell have none, Claude Code has).
  function needsPasteConfirm(text, bracketed) {
    return !bracketed && /[\r\n]/.test(String(text || ""));
  }
  // a Set that must not grow for ever loses its oldest entries
  function capSet(set, max) {
    if (!set || set.size <= max) return set;
    const drop = set.size - max;
    let i = 0;
    for (const k of set) {
      if (i++ >= drop) break;
      set.delete(k);
    }
    return set;
  }
  // the next session after the active one that waits for an answer
  function nextAsking(list, active) {
    const n = list.length;
    if (!n) return null;
    const start = Math.max(0, list.indexOf(active));
    for (let k = 1; k <= n; k++) {
      const t = list[(start + k) % n];
      if (t && t.asking && t !== active) return t;
    }
    return null;
  }
  // Files that run when they are "opened". They are shown and can be edited, but never started. The same list as FileKind.Script in
  // app/Files.cs, a test compares them.
  const SCRIPT_EXTS = [
    ".bat",
    ".cmd",
    ".ps1",
    ".psm1",
    ".psd1",
    ".ps1xml",
    ".vbs",
    ".vbe",
    ".js",
    ".jse",
    ".mjs",
    ".cjs",
    ".wsf",
    ".wsh",
    ".ws",
    ".wsc",
    ".sct",
    ".hta",
    ".py",
    ".pyw",
    ".sh",
    ".bash",
    ".zsh",
    ".reg",
    ".inf",
    ".url",
    ".scf",
    ".vb",
    ".ahk",
    ".rb",
    ".pl",
    ".php",
    ".lua",
    ".command",
    ".tool",
    ".ksh",
    ".csh",
    ".tcsh",
    ".fish",
    ".applescript",
  ];
  function isScriptPath(p) {
    const m = /\.[A-Za-z0-9]+$/.exec(String(p == null ? "" : p));
    return !!m && SCRIPT_EXTS.includes(m[0].toLowerCase());
  }
  const SCRIPT_NOTE = "This is a script. Chilli shows it as text and never runs it.";
  // scripts are only shown in the file manager
  function defaultAppLabel(p) {
    return isScriptPath(p) ? Os.text("Open with default app (script: shows it in Explorer)") : "Open with default app";
  }
  // Paths in the text of a terminal or chat: "quoted paths with spaces", C:\abs, file:///C:/x, ~\x, .\x, rel\dir\file.ext and name.md,
  // each with an optional :line:col or (line,col). Punctuation at the end is no part of it, nor is a bracket without its partner.
  // Part of a web address or word is no path. Gives [{start, end, text}], end not included.
  const LINK_RE =
    /"([A-Za-z]:[\\/][^"<>|*?\r\n]*)"|'([A-Za-z]:[\\/][^'<>|*?\r\n]*)'|(?:file:\/\/\/)?[A-Za-z]:[\\/][^\s"'<>|*?`]*|~[\\/][^\s"'<>|*?`]+|\.{1,2}[\\/][^\s"'<>|*?`]+|(?:[\w.@-]+[\\/])+[\w.@-]+\.[A-Za-z0-9]{1,8}(?::\d+(?::\d+)?|\(\d+(?:,\d+)?\))?|[\w.@-]+\.(?:md|markdown)(?::\d+(?::\d+)?)?/g;
  // Mac: /abs/path needs two parts, so that "/clear" is no link. A shell writes a space in a name as "\ ".
  const LINK_MAC =
    /"((?:~?\/)[^"<>|*?\r\n\\]*)"|'((?:~?\/)[^'<>|*?\r\n\\]*)'|(?:file:\/\/|~)?\/(?:\\[ ()&'\[\]]|[^\s"'<>|*?`\\])*|\.{1,2}\/(?:\\[ ()&'\[\]]|[^\s"'<>|*?`\\])+|(?:[\w.@-]+\/)+[\w.@-]+\.[A-Za-z0-9]{1,8}(?::\d+(?::\d+)?|\(\d+(?:,\d+)?\))?|[\w.@-]+\.(?:md|markdown)(?::\d+(?::\d+)?)?/g;
  const macLink = s => s[0] !== "/" || /^\/[^\/]+\/./.test(s);
  function trimLinkTail(s) {
    const n = c => s.split(c).length - 1;
    for (;;) {
      const l = s.slice(-1);
      if (/[.,;:!?'"]/.test(l)) {
        s = s.slice(0, -1);
        continue;
      }
      if ((l === ")" && n(")") > n("(")) || (l === "]" && n("]") > n("[")) || (l === "}" && n("}") > n("{"))) {
        s = s.slice(0, -1);
        continue;
      }
      return s;
    }
  }
  function findPathLinks(text) {
    text = String(text == null ? "" : text);
    const out = [],
      RE = Os.mac ? LINK_MAC : LINK_RE;
    RE.lastIndex = 0;
    let m;
    while ((m = RE.exec(text))) {
      const q = m[1] != null ? m[1] : m[2];
      let start = m.index,
        s;
      if (q != null) {
        start = m.index + 1;
        s = q;
      } else {
        const prev = text[m.index - 1] || "";
        if (prev && /[\w\/\\:.@~-]/.test(prev)) continue;
        s = trimLinkTail(m[0]);
        if (Os.mac && !macLink(s)) continue;
      }
      if (s.length < 3) continue;
      out.push({ start, end: start + s.length, text: s });
    }
    return out;
  }
  // Names with spaces and no quotes: C:\My files\a b.txt. The text does not say where such a path ends, only the disk does. Gives for
  // each link the longer texts it could be, longest first. A relative one can also begin earlier: My files\a.txt
  const SPACED_MAX = 300, // characters after the start of the link
    WORDS_AFTER = 12,
    WORDS_BEFORE = 4;
  const SPACED_END = /["'<>|*?`\t\r\n\u2500-\u259F]| {2}| (?=(?:[A-Za-z]:|~|\.{1,2})[\\/])/;
  function longerLinks(text, link) {
    const out = [];
    if (/["']/.test(text[link.start - 1] || "")) return out;
    const starts = [link.start];
    if (!/^(?:[A-Za-z]:|~|\.{1,2}|file:|\/)/i.test(link.text)) {
      const before = text.slice(Math.max(0, link.start - SPACED_MAX), link.start);
      for (let i = before.length - 1; i > 0 && starts.length <= WORDS_BEFORE && before[i] === " ";) {
        const from = before.lastIndexOf(" ", i - 1) + 1,
          word = before.slice(from, i);
        if (!word || /["'<>|*?`:\\/\t\u2500-\u259F]/.test(word)) break;
        starts.push(link.start - before.length + from);
        i = from - 1;
      }
    }
    let rest = text.slice(link.end, link.start + SPACED_MAX);
    const stop = SPACED_END.exec(rest);
    if (stop) rest = rest.slice(0, stop.index);
    const ends = [link.end];
    for (let i = rest.indexOf(" ", 1); ends.length <= WORDS_AFTER; i = rest.indexOf(" ", i + 1)) {
      const end = link.end + trimLinkTail(i < 0 ? rest : rest.slice(0, i)).length;
      if (end > ends[ends.length - 1] && rest.includes(" ")) ends.push(end);
      if (i < 0) break;
    }
    for (const start of starts)
      for (const end of ends)
        if (start !== link.start || end !== link.end) out.push({ start, end, text: text.slice(start, end) });
    return out.sort((a, b) => b.text.length - a.text.length);
  }
  // The links with their longer texts where isThere(text) says yes. A link inside a longer one is left out.
  function joinSpaced(text, links, isThere) {
    const out = [];
    for (const link of links) {
      const last = out[out.length - 1];
      if (last && link.start < last.end) continue;
      const best = longerLinks(text, link).find(x => (!last || x.start >= last.end) && isThere(x.text));
      out.push(best || link);
    }
    return out;
  }
  // A link's text as {path, line, col}, or null. "~" is the home folder, a relative path starts at cwd, . and .. are worked out (never
  // above the drive). Network, device, "C:foo" and "\foo" paths are refused. It can be a folder, the program looks.
  function resolveLinkPath(raw, cwd, home) {
    let s = String(raw == null ? "" : raw).trim();
    if (!s || s.length > 4096) return null;
    if (/^(["']).*\1$/.test(s)) s = s.slice(1, -1);
    if (/^file:\/\/\//i.test(s)) {
      s = s.slice(Os.mac ? 7 : 8);
      try {
        s = decodeURIComponent(s);
      } catch (e) {
        return null;
      }
    } else if (/^file:/i.test(s)) return null;
    let line = 0,
      col = 0,
      m = /:(\d+)(?::(\d+))?$/.exec(s) || /\((\d+)(?:,(\d+))?\)$/.exec(s);
    if (m && m.index > 1) {
      line = +m[1];
      col = m[2] ? +m[2] : 0;
      s = s.slice(0, m.index);
    }
    if (Os.mac) {
      s = s.replace(/^file:\/\//, "").replace(/\\(.)/g, "$1");
      if (/^~(\/|$)/.test(s)) {
        if (!isLocalDrivePath(home || "")) return null;
        s = String(home).replace(/\/+$/, "") + s.slice(1);
      } else if (s[0] === "~")
        return null; // ~someone
      else if (s[0] !== "/") {
        if (!isLocalDrivePath(cwd || "")) return null;
        s = String(cwd).replace(/\/+$/, "") + "/" + s;
      }
      if (!isLocalDrivePath(s)) return null;
      const o = [];
      for (const p of s.split("/")) {
        if (!p || p === ".") continue;
        if (p === "..") o.pop();
        else o.push(p);
      }
      s = "/" + o.join("/");
      return isPlainFilePath(s) ? { path: s, line, col } : null;
    }
    s = s.replace(/\//g, "\\");
    if (/^\\\\/.test(s)) return null; // network or device
    if (/^~(\\|$)/.test(s)) {
      if (!isLocalDrivePath(home || "")) return null;
      s = String(home).replace(/[\\/]+$/, "") + s.slice(1);
    }
    if (/^[A-Za-z]:\\/.test(s)) {
    } else if (/^[A-Za-z]:/.test(s) || /^\\/.test(s))
      return null; // C:foo and \foo depend on what the program thinks is the current folder
    else {
      if (!isLocalDrivePath(cwd || "")) return null;
      s = String(cwd).replace(/[\\/]+$/, "") + "\\" + s;
    }
    const parts = s.split(/\\+/),
      out = [parts[0]];
    for (let i = 1; i < parts.length; i++) {
      const p = parts[i];
      if (!p || p === ".") continue;
      if (p === "..") {
        if (out.length > 1) out.pop();
        continue;
      }
      out.push(p);
    }
    s = out.length === 1 ? out[0] + "\\" : out.join("\\");
    if (!isPlainFilePath(s)) return null;
    return { path: s, line, col };
  }
  // where a link in one long line is on the screen. firstY = row of the line's start (from 1), cols = width of the terminal
  function linkRange(start, end, firstY, cols) {
    const a = start,
      b = Math.max(start, end - 1);
    return {
      start: { x: (a % cols) + 1, y: firstY + Math.floor(a / cols) },
      end: { x: (b % cols) + 1, y: firstY + Math.floor(b / cols) },
    };
  }
  const api = {
    Os,
    isLocalDrivePath,
    isPlainFilePath,
    cleanText,
    pasteClean,
    needsPasteConfirm,
    capSet,
    nextAsking,
    SCRIPT_EXTS,
    isScriptPath,
    SCRIPT_NOTE,
    defaultAppLabel,
    findPathLinks,
    longerLinks,
    joinSpaced,
    resolveLinkPath,
    linkRange,
  };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  else Object.assign(root, api);
})(typeof window !== "undefined" ? window : this);
