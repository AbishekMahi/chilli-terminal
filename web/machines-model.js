// Paths and tab numbers of your own machines: no DOM, tested by tests/test-machines.js, loaded before app.js.
// A file on a machine is "ssh:<8 letters>:/path". Names there may hold "\" and are case-sensitive, so the path helpers of
// app.js hand such paths to these. A machine tab has a number from ID_BASE up (MachineIds.Base in app\Machines.cs).
(function (root) {
  "use strict";
  const ID_BASE = 1900000000,
    RE = /^ssh:([a-z0-9]{8}):(\/[\s\S]*)$/;
  const is = p => typeof p === "string" && p.startsWith("ssh:");
  const parse = p => {
    const m = RE.exec(String(p || ""));
    return m ? { mid: m[1], path: m[2] } : null;
  };
  const make = (mid, path) => "ssh:" + mid + ":" + path;
  const trim = p => {
    const x = parse(p);
    return x ? make(x.mid, x.path.replace(/\/+$/, "") || "/") : p;
  };
  function join(a, b) {
    const x = parse(a);
    return x ? make(x.mid, x.path.replace(/\/+$/, "") + "/" + b) : "";
  }
  function dir(p) {
    const x = parse(p);
    if (!x) return p;
    const s = x.path.replace(/\/+$/, ""),
      i = s.lastIndexOf("/");
    return make(x.mid, i <= 0 ? "/" : s.slice(0, i));
  }
  function leaf(p) {
    const x = parse(p);
    if (!x) return p;
    return x.path.replace(/\/+$/, "").split("/").pop() || "/";
  }
  // a link inside a file of a machine stays on that machine: "../x" and "/x" are resolved there, never on this PC
  function link(from, href) {
    const x = parse(from);
    if (!x) return "";
    const base = href.startsWith("/") ? href : parse(dir(from)).path + "/" + href,
      out = [];
    for (const s of base.split("/")) {
      if (!s || s === ".") continue;
      if (s === "..") {
        out.pop();
        continue;
      }
      out.push(s);
    }
    return make(x.mid, "/" + out.join("/"));
  }
  // what a person reads: "Server: /home/me/x"
  const show = (p, nameOf) => {
    const x = parse(p);
    return x ? (nameOf(x.mid) || "Machine") + ": " + x.path : p;
  };
  const nextId = used => {
    let n = ID_BASE;
    for (const i of used) if (i >= ID_BASE && i >= n) n = i;
    return n + 1;
  };
  const slot = () => {
    const b = new Uint8Array(6);
    crypto.getRandomValues(b);
    return Array.from(b, x => "abcdefghijklmnopqrstuvwxyz012345"[x & 31]).join("");
  };
  // tabs to bring back after a restart, from local storage: anything odd is dropped
  const cleanTabs = l =>
    (Array.isArray(l) ? l : [])
      .filter(x => x && /^[a-z0-9]{8}$/.test(x.mid) && /^[a-z0-9]{6}$/.test(x.slot))
      .slice(0, 20)
      .map(x => ({ mid: x.mid, slot: x.slot, name: String(x.name || "").slice(0, 120) }));
  // did a real click or key in the explorer, the viewer or a save question cause this? Only then may a request for a machine's
  // file log in or ask for a passphrase. Switching tabs, a settings reload, a layout change or an agent never does (app.js J)
  const PLACES = ["eh", "eb", "vtabs", "vh", "vb", "cfm"];
  const byUser = ev =>
    !!(
      ev &&
      ev.isTrusted &&
      /^(?:click|auxclick|dblclick|keydown)$/.test(ev.type) &&
      ev.composedPath().some(n => PLACES.includes(n.id))
    );
  // a click that closes or switches a tab shows ANOTHER file as a side effect: what runs inside quiet() is not something the user asked to open
  let calm = 0;
  const quiet = fn => {
    calm++;
    try {
      return fn();
    } finally {
      calm--;
    }
  };
  // user = may log in or ask; for a write always, because only Save writes
  const request = (o, ev) =>
    is(o.path) && /^(?:ls|read|write)$/.test(o.t)
      ? Object.assign(o, { user: o.t === "write" || (!calm && byUser(ev)) })
      : o;
  // a dropped program leaves its screen modes on: back to the normal screen, no mouse reports, cursor visible
  const RESET = "\x1b[!p\x1b[?1049l\x1b[?1000l\x1b[?1002l\x1b[?1003l\x1b[?1006l\x1b[?2004l\x1b[?25h\x1b[0m";
  const api = {
    ID_BASE,
    is,
    parse,
    make,
    trim,
    join,
    dir,
    leaf,
    link,
    show,
    nextId,
    slot,
    cleanTabs,
    byUser,
    quiet,
    request,
    RESET,
  };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  else root.MPath = api;
})(this);
