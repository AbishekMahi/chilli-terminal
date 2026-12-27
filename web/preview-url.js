/* Which addresses the preview may open (no DOM). Same rules as PreviewUrl in app/PreviewUrl.cs; both are checked against
   tests/preview-url-cases.json. The window's check is the one that counts (it runs on every navigation, frame, new window and
   request); this copy gives the address bar its error text before anything is sent.

   Strict on the raw string, never "cleaned": a cleaned URL would point somewhere else.
     http / https: host localhost, *.localhost, 127.x.x.x (canonical dotted form), [::1], or a host listed in
       preview.allowHosts ("dev.test", "*.dev.test", a private/loopback IP). Refused: userinfo (anything with @ before
       the path), backslashes, % in the host, non-ASCII, spaces or control characters anywhere, non-canonical IPv4
       (2130706433, 0x7f.0.0.1, 0177.0.0.1, 127.1), a trailing dot, an empty host, ports outside 1-65535 or with a
       leading zero, and every other scheme (ftp, ws, data, javascript, blob, about, chrome, edge, view-source ...).
     file: file:///C:/... only, a plain local-drive path (isPlainFilePath: no UNC, no device names) ending in .html, .htm
       or .svg.
   Private LAN addresses (10/8, 172.16/12, 192.168/16, 169.254/16, 100.64/10, fc00::/7, fe80::/10) and 0.0.0.0/8 are
   refused unless preview.allowHosts lists them. Public addresses are never on the allow-list.
   Websites: check(raw, allow, true) allows only sites of the internet and nothing of this computer or its network. The user
   opens one by typing its address or saying yes to it; the preview is then a separate one. */
(function (root) {
  "use strict";
  const MAX = 65536; // as in PreviewUrl.cs
  const SCAN_CHARS = 8192;
  const SCAN_URLS = 20;
  const FILE_EXTS = [".html", ".htm", ".svg"];
  const Os = typeof module !== "undefined" && module.exports ? require("./os.js") : root.Os,
    osT = Os.text;
  const isPlain =
    typeof module !== "undefined" && module.exports
      ? require("./safe.js").isPlainFilePath
      : p => root.isPlainFilePath(p);

  // "a.b.c.d" with each part 0-255, plain decimal, no leading zero -> [a,b,c,d]; anything else -> null
  function ipv4(h) {
    const p = h.split(".");
    if (p.length !== 4) return null;
    const o = [];
    for (const x of p) {
      if (!/^(0|[1-9][0-9]{0,2})$/.test(x)) return null;
      const n = +x;
      if (n > 255) return null;
      o.push(n);
    }
    return o;
  }
  // the last label looks like a number (WHATWG: then the whole host is an IPv4 address in some notation)
  const numericTail = h => /^(0[xX][0-9a-fA-F]*|[0-9]+)$/.test(h.split(".").pop());

  // host class: "loopback" | "unspecified" | "private" | "public" | "name"   (host already lowercased, no brackets)
  function hostClass(h) {
    if (h === "localhost" || h.endsWith(".localhost")) return "loopback";
    if (h.includes(":")) {
      // IPv6 literal (canonical forms only reach here)
      if (h === "::1") return "loopback";
      if (h === "::") return "unspecified";
      if (/^f[cd][0-9a-f]{0,2}:/.test(h) || /^fe[89ab][0-9a-f]?:/.test(h)) return "private";
      return "public";
    }
    const v = ipv4(h);
    if (!v) return "name";
    if (v[0] === 127) return "loopback";
    if (v[0] === 0) return "unspecified";
    if (
      v[0] === 10 ||
      (v[0] === 172 && v[1] >= 16 && v[1] <= 31) ||
      (v[0] === 192 && v[1] === 168) ||
      (v[0] === 169 && v[1] === 254) ||
      (v[0] === 100 && v[1] >= 64 && v[1] <= 127)
    )
      return "private";
    return "public";
  }

  // preview.allowHosts entries: "name", "*.suffix", or a loopback/private/unspecified IP literal ("[fd00::1]" or "fd00::1").
  // Public IP literals and malformed entries are ignored (the preview is never a general browser).
  function cleanAllow(list) {
    const out = [];
    if (!Array.isArray(list)) return out;
    for (let e of list) {
      if (typeof e !== "string") continue;
      e = e.trim().toLowerCase();
      if (e.startsWith("[") && e.endsWith("]")) e = e.slice(1, -1);
      if (!e || e.length > 253) continue;
      if (e.includes(":")) {
        if (/^[0-9a-f:]+$/.test(e) && hostClass(e) !== "public") out.push(e);
        continue;
      }
      const w = e.startsWith("*.") ? e.slice(2) : e;
      if (!/^[a-z0-9_-]+(\.[a-z0-9_-]+)*$/.test(w)) continue;
      if (numericTail(w)) {
        if (e !== w || !ipv4(w) || hostClass(w) === "public") continue;
      }
      out.push(e);
    }
    return out;
  }
  function listed(h, allow) {
    for (const e of allow) {
      if (e === h) return true;
      if (e.startsWith("*.") && h.endsWith(e.slice(1)) && h.length > e.length - 1) return true;
    }
    return false;
  }

  const bad = why => ({ ok: false, why });
  // check(raw, allowHosts) -> {ok:true, kind:"http"|"file", url, host, port, cls, listed, path?} | {ok:false, why}
  const OWN_NAMES = /\.(local|lan|home|internal|intranet|corp|home\.arpa|test|localhost)$/;
  function isSite(host) {
    const c = hostClass(host);
    return !host.includes(":") && (c === "public" || c === "name") && host.includes(".") && !OWN_NAMES.test(host);
  }
  function check(raw, allowHosts, web) {
    if (typeof raw !== "string" || !raw.length) return bad("empty");
    if (raw.length > MAX) return bad("too long");
    if (/[^\x21-\x7e]/.test(raw)) return bad("spaces, control or non-ASCII characters");
    const allow = cleanAllow(allowHosts);
    const m = /^([A-Za-z][A-Za-z0-9+.-]*):/.exec(raw);
    if (!m) return bad("no scheme");
    const scheme = m[1].toLowerCase();
    if (scheme === "file" && !web) return checkFile(raw.slice(m[0].length));
    if (scheme !== "http" && scheme !== "https") return bad("scheme " + scheme + ": not allowed");
    let rest = raw.slice(m[0].length);
    if (rest.includes("\\")) return bad("backslash");
    if (!rest.startsWith("//")) return bad("missing //");
    rest = rest.slice(2);
    const end = rest.search(/[/?#]/);
    const auth = end < 0 ? rest : rest.slice(0, end);
    let tail = end < 0 ? "/" : rest.slice(end);
    if (tail[0] !== "/") tail = "/" + tail;
    if (auth.includes("@")) return bad("user name or password in the URL");
    if (auth.includes("%")) return bad("escaped characters in the host");
    let host,
      port = "";
    if (auth.startsWith("[")) {
      const c = auth.indexOf("]");
      if (c < 0) return bad("bad IPv6 address");
      host = auth.slice(1, c).toLowerCase();
      const after = auth.slice(c + 1);
      if (after) {
        if (after[0] !== ":") return bad("bad host");
        port = after.slice(1);
        if (!port) return bad("empty port");
      }
      if (host !== "::1" && !/^[0-9a-f:]+$/.test(host)) return bad("bad IPv6 address");
      if (host.includes(".") || host.startsWith("::ffff")) return bad("non-canonical IP address");
    } else {
      const c = auth.indexOf(":");
      host = (c < 0 ? auth : auth.slice(0, c)).toLowerCase();
      if (c >= 0) {
        port = auth.slice(c + 1);
        if (!port) return bad("empty port");
      }
      if (!host) return bad("empty host");
      if (!/^[a-z0-9_.-]+$/.test(host)) return bad("bad characters in the host");
      if (host.endsWith(".")) return bad("trailing dot");
      if (host.startsWith(".") || host.includes("..")) return bad("empty label");
      if (numericTail(host) && !ipv4(host)) return bad("non-canonical IP address");
    }
    if (port) {
      if (!/^[1-9][0-9]{0,4}$/.test(port) || +port > 65535) return bad("bad port");
    }
    const cls = hostClass(host);
    const isListed = !web && listed(host, allow);
    if (web) {
      if (!isSite(host)) return bad("a website cannot open addresses of this computer or its network");
    } else if (cls !== "loopback" && !isListed) {
      if (cls === "private") return bad("LAN address (add it to preview.allowHosts to allow it)");
      if (cls === "unspecified") return bad("0.0.0.0 is not a real address");
      return bad("not a local address: open it in your browser");
    }
    const hb = host.includes(":") ? "[" + host + "]" : host;
    return {
      ok: true,
      kind: "http",
      url: scheme + "://" + hb + (port ? ":" + port : "") + tail,
      host,
      port: port ? +port : scheme === "https" ? 443 : 80,
      cls: web ? "web" : isListed && cls !== "loopback" ? "listed" : cls,
      listed: isListed,
    };
  }

  function checkFile(rest) {
    if (rest.includes("\\")) return bad("backslash");
    if (!rest.startsWith("///")) return bad(osT("only local files (file:///C:/...)"));
    let p = rest.slice(Os.mac ? 2 : 3);
    const q = p.search(/[?#]/);
    if (q >= 0) p = p.slice(0, q);
    let d;
    try {
      d = decodeURIComponent(p);
    } catch (e) {
      return bad("bad escape");
    }
    if (/[\x00-\x1f\x7f]/.test(d)) return bad("control characters");
    d = Os.native(d);
    if (!(Os.mac ? /^\/[^\/]/ : /^[A-Za-z]:\\/).test(d)) return bad(osT("only local drive files"));
    if (!isPlain(d)) return bad("not a plain local file path");
    const low = d.toLowerCase();
    if (!FILE_EXTS.some(x => low.endsWith(x))) return bad("only .html, .htm and .svg files");
    return {
      ok: true,
      kind: "file",
      url: (Os.mac ? "file://" : "file:///") + p,
      host: "",
      port: 0,
      cls: "file",
      listed: false,
      path: d,
    };
  }

  // what the URL bar accepts as typing: "localhost:5173", ":5173", "5173", "C:\site\index.html", "127.0.0.1/x" ... -> a URL
  // to check (never a different host than typed). Returns the string unchanged when it already has a scheme.
  function fromInput(s) {
    s = String(s == null ? "" : s).trim();
    if (!s) return "";
    if (/^[0-9]{1,5}$/.test(s)) return "http://localhost:" + s + "/";
    if (/^:[0-9]{1,5}(\/.*)?$/.test(s)) return "http://localhost" + s;
    if (Os.mac && /^\/[^\/]/.test(s)) return "file://" + s.split("/").map(encodeURIComponent).join("/");
    if (/^[A-Za-z]:[\\/]/.test(s)) {
      const enc = s
        .replace(/\\/g, "/")
        .split("/")
        .map((x, i) => (i === 0 ? x : encodeURIComponent(x)))
        .join("/");
      return "file:///" + enc;
    }
    if (
      /^[A-Za-z][A-Za-z0-9+.-]*:\/\//.test(s) ||
      /^(javascript|data|blob|about|view-source|chrome|edge|mailto|file):/i.test(s)
    )
      return s;
    return "http://" + s;
  }

  // Words that are no address -> the address of a search for them, else "". Only for what the user typed.
  function search(s) {
    s = String(s == null ? "" : s).trim();
    if (!s || s.length > 500 || /^[a-z][a-z0-9+.-]*:/i.test(s) || /^[\/\\:]/.test(s) || /^[0-9]{1,5}$/.test(s))
      return "";
    const word = s.split(/\s/)[0],
      first = s.split(/[/?#]/)[0];
    // an address with a mistake in it stays here: it can hold a key
    if (/^(localhost|\d+(\.\d+){3}|\[)/i.test(word) && /[:/]/.test(word)) return "";
    if (/^https?\W/i.test(word) || /\/.*[?=&]/.test(word) || /[?&][^\s=]*=/.test(word)) return "";
    if (!/\s/.test(s) && (/[.:]/.test(first) || /^localhost$/i.test(first))) return "";
    return "https://www.google.com/search?q=" + encodeURIComponent(s);
  }
  // Without the parts of an address that can hold a key: for what is kept on the disk.
  const plainUrl = u => u.replace(/[?#].*$/, "").replace(/^(https?:\/\/[^\/]+\/).*[^\/]{24}.*$/, "$1");

  // a localhost URL printed in a terminal ("Local: http://localhost:5173/"); text is already free of ANSI codes
  // The whole token is taken (up to a space or quote) and must pass check(): "http://localhost@evil.com" is refused, not cut short.
  const SEEN = /\bhttps?:\/\/[^\s'"<>`)]+/gi;
  function findLocalUrl(text) {
    if (typeof text !== "string" || !text) return "";
    if (text.length > SCAN_CHARS) text = text.slice(-SCAN_CHARS);
    SEEN.lastIndex = 0;
    let m,
      k = 0;
    while ((m = SEEN.exec(text)) && k++ < SCAN_URLS) {
      let u = m[0].replace(/[.,;:]+$/, "");
      if (u.endsWith("]") && !/\[::1\]$/.test(u)) u = u.slice(0, -1).replace(/[.,;:]+$/, "");
      if (!/^https?:\/\/(localhost|127\.|\[::1\]|[a-z0-9-]+\.localhost)/i.test(u)) continue;
      const r = check(u, []);
      if (r.ok) return r.url;
    }
    return "";
  }

  const api = {
    previewCheck: check,
    previewHostClass: hostClass,
    previewCleanAllow: cleanAllow,
    previewFromInput: fromInput,
    previewSearch: search,
    previewPlainUrl: plainUrl,
    previewFindLocalUrl: findLocalUrl,
  };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  else Object.assign(root, api);
})(this);
