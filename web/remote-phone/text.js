/* Text of a chat for the phone page: Claude's simple formatting (headings, lists, code, bold, links) as page elements. Never as
   HTML: every piece goes in as text. Only http and https become links. tests/test-phone-text.js */
(function (root) {
  "use strict";
  // null = no link. local: an address that only exists on the computer
  function url(s) {
    let u;
    try {
      u = new URL(s);
    } catch (e) {
      return null;
    }
    if (
      (u.protocol !== "https:" && u.protocol !== "http:") ||
      u.username ||
      u.password ||
      s.length > 2000 ||
      /[\u2022\s]|\[redacted\]/.test(s)
    )
      return null;
    const h = u.hostname.replace(/^\[|\]$/g, "");
    return {
      href: u.href,
      host: u.host,
      local: h === "localhost" || /\.localhost$/.test(h) || /^(127\.|0\.0\.0\.0$)/.test(h) || h === "::1",
    };
  }
  // the end of a sentence is not part of an address
  const trim = s => {
    for (;;) {
      const c = s[s.length - 1];
      if (/[.,;:!?'"\u2026*_~]/.test(c)) s = s.slice(0, -1);
      else if (c === ")" && s.split(")").length > s.split("(").length) s = s.slice(0, -1);
      else if (c === "]" && !s.includes("[")) s = s.slice(0, -1);
      else return s;
    }
  };
  const TOKEN =
    /`([^`\n]+)`|\*\*([^*\n]+)\*\*|\[([^\]\n]{1,300})\]\((https?:\/\/[^\s)]+)\)|(https?:\/\/[^\s<>"'`|\u2500-\u257f]+)/g;
  // [{k:"text"|"code"|"bold"|"link", x, u}]
  function inline(s) {
    const out = [];
    let at = 0,
      m;
    TOKEN.lastIndex = 0;
    const add = (k, x, u) => {
      if (x) out.push(u ? { k, x, u } : { k, x });
    };
    while ((m = TOKEN.exec(s))) {
      add("text", s.slice(at, m.index));
      at = TOKEN.lastIndex;
      if (m[1]) add("code", m[1]);
      else if (m[2]) add("bold", m[2]);
      else {
        const raw = m[5] ? trim(m[5]) : m[4],
          u = url(raw);
        if (m[5]) at = TOKEN.lastIndex = m.index + raw.length;
        if (!u) add("text", m[5] ? raw : m[0]);
        else add("link", m[5] ? raw : (url(m[3]) || {}).href === u.href ? raw : m[3] + " (" + u.host + ")", u);
      } // a name never hides where it goes
    }
    add("text", s.slice(at));
    return out;
  }
  // [{k:"p"|"h"|"li"|"code"|"quote"|"table"|"hr", x, n}]
  function blocks(s) {
    const out = [],
      L = String(s).split("\n");
    let p = [];
    const flush = () => {
      if (p.length) out.push({ k: "p", x: p.join("\n") });
      p = [];
    };
    for (let i = 0; i < L.length; i++) {
      const l = L[i];
      let m;
      if ((m = /^\s*(```+|~~~+)\s*([\w+#.-]*)/.exec(l))) {
        flush();
        const end = m[1],
          c = [];
        while (++i < L.length && !L[i].trim().startsWith(end)) c.push(L[i]);
        out.push({ k: "code", x: c.join("\n"), n: m[2] });
      } else if (!l.trim()) flush();
      else if ((m = /^\s{0,3}#{1,6}\s+(.*)$/.exec(l))) {
        flush();
        out.push({ k: "h", x: m[1] });
      } else if (/^\s{0,3}([-*_])(\s*\1){2,}\s*$/.test(l)) {
        flush();
        out.push({ k: "hr", x: "" });
      } else if ((m = /^(\s*)([-*\u2022]|\d{1,3}[.)])\s+(.*)$/.exec(l))) {
        flush();
        out.push({ k: "li", x: m[3], n: /\d/.test(m[2]) ? m[2] : "\u2022", d: Math.min(3, m[1].length >> 1) });
      } else if ((m = /^\s{0,3}>\s?(.*)$/.exec(l))) {
        flush();
        out.push({ k: "quote", x: m[1] });
      } else if (/^\s*\|.*\|\s*$/.test(l)) {
        flush();
        const c = [l.trim()];
        while (i + 1 < L.length && /^\s*\|.*\|\s*$/.test(L[i + 1])) c.push(L[++i].trim());
        out.push({
          k: "table",
          x: c
            .filter(r => !/^\|[\s:|-]+\|$/.test(r))
            .map(r =>
              r
                .slice(1, -1)
                .split("|")
                .map(z => z.trim()),
            ),
        });
      } else p.push(l);
    }
    flush();
    return out;
  }
  const links = s =>
    inline(String(s))
      .filter(t => t.k === "link")
      .map(t => t.u);
  const T = { url, inline, blocks, links };
  if (typeof module === "object" && module.exports) {
    module.exports = T;
    return;
  }

  const el = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x != null) e.textContent = x;
    return e;
  };
  T.link = (x, u) => {
    if (u.local) {
      const s = el("span", "loc", x);
      s.title = "Only on your computer";
      return s;
    }
    const a = el("a", "", x);
    a.href = u.href;
    a.target = "_blank";
    a.rel = "noopener noreferrer";
    return a;
  };
  const put = (e, s) => {
    for (const t of inline(s))
      e.append(
        t.k === "text" ? t.x : t.k === "link" ? T.link(t.x, t.u) : el(t.k === "code" ? "code" : "strong", "", t.x),
      );
    return e;
  };
  // terminal text: only addresses become links, everything else stays as it is
  T.raw = (e, s) => {
    let at = 0,
      m;
    const R = /https?:\/\/[^\s<>"'`|\u2500-\u257f]+/g;
    while ((m = R.exec(s))) {
      const raw = trim(m[0]),
        u = url(raw);
      if (!u) continue;
      e.append(s.slice(at, m.index), T.link(raw, u));
      at = m.index + raw.length;
    }
    e.append(s.slice(at));
    return e;
  };
  T.draw = (box, s, copy) => {
    for (const b of blocks(s)) {
      if (b.k === "code") {
        const w = el("div", "cb"),
          h = el("div", "cbh"),
          k = el("button", "", "Copy");
        k.type = "button";
        k.onclick = () => copy(b.x, k);
        h.append(el("span", "", b.n || "code"), k);
        w.append(h, el("pre", "", b.x));
        box.append(w);
      } else if (b.k === "li") {
        const r = el("div", "li d" + b.d);
        r.append(el("span", "bu", b.n), put(el("span", ""), b.x));
        box.append(r);
      } else if (b.k === "table") {
        const w = el("div", "tw"),
          t = el("table");
        b.x.forEach((r, i) => {
          const tr = el("tr");
          for (const c of r) tr.append(put(el(i ? "td" : "th"), c));
          t.append(tr);
        });
        w.append(t);
        box.append(w);
      } else if (b.k === "hr") box.append(el("hr"));
      else box.append(put(el(b.k === "h" ? "h3" : b.k === "quote" ? "blockquote" : "p"), b.x));
    }
  };
  root.PhoneText = T;
})(typeof self !== "undefined" ? self : this);
