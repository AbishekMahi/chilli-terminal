// What every other script of the page starts with: messages to the program (post, J), short names for the page ($, $$), stored
// values, the list of sessions and small path helpers. All page scripts share their top-level names.
"use strict";
// J: a message as JSON. MPath.request marks what the user really clicked.
const host = window.chrome.webview,
  post = s => host.postMessage(s),
  J = o => post("J" + JSON.stringify(MPath.request(o, window.event)));
// Errors of the page go into the program's error log: their kind and the places in Chilli's scripts, never their text.
let pageErrors = 0;
const pageError = e => {
  const known = e instanceof Error; // anything else can be data of a session
  if (++pageErrors <= 50)
    post("J" + JSON.stringify({ t: "pageError", kind: known ? e.name : "", stack: (known && e.stack) || "" }));
};
addEventListener("error", e => {
  if (e.error) pageError(e.error);
});
addEventListener("unhandledrejection", e => pageError(e.reason));
const $ = s => document.querySelector(s),
  $$ = s => [...document.querySelectorAll(s)];

const store = {
  get: (k, d) => {
    try {
      const v = localStorage.getItem("term." + k);
      return v === null ? d : JSON.parse(v);
    } catch (e) {
      return d;
    }
  },
  set: (k, v) => {
    try {
      localStorage.setItem("term." + k, JSON.stringify(v));
    } catch (e) {
      // storage is full or switched off: the value lasts until the window closes
    }
  },
};
const NARROW = () => innerWidth <= 820;
let showSide = store.get("side", null),
  showExp = store.get("exp", null);

const tabs = [],
  byId = {};
let active = null,
  nextId = 1;
const termsEl = $("#terms");
const leaf = p =>
  MPath.is(p)
    ? MPath.leaf(p)
    : (p || "")
        .replace(/[\\/]+$/, "")
        .split(/[\\/]/)
        .pop() ||
      p ||
      "";
const short = p => {
  p = p || "";
  return cleanText(HOME && p.toLowerCase().startsWith(HOME.toLowerCase()) ? "~" + p.slice(HOME.length) : p, 4096);
};
const joinP = (a, b) => (MPath.is(a) ? MPath.join(a, b) : a.replace(/[\\/]+$/, "") + Os.native("/") + b);
const lowP = p => (MPath.is(p) ? MPath.trim(p) : p.replace(/[\\/]+$/, "").toLowerCase());
// an absolute path for what a person or a program wrote; network paths give ""
const absPath = (p, cwd) => {
  p = Os.native(p.trim().replace(/^["'(]+|["'),;]+$/g, ""));
  if (Os.mac)
    return p.startsWith("//")
      ? ""
      : p[0] === "/"
        ? p
        : p.startsWith("~/")
          ? joinP(HOME, p.slice(2))
          : joinP(cwd || EX.root || HOME, p);
  return /^[A-Za-z]:\\/.test(p) ? p : /^[\\/]{2}/.test(p) ? "" : joinP(cwd || EX.root || HOME, p);
};
const dirOf = p => (MPath.is(p) ? MPath.dir(p) : p.replace(/[\\/][^\\/]*$/, "") || (Os.mac ? "/" : ""));
function normPath(p) {
  const out = [];
  const S = Os.native("/");
  for (const part of p.split(S)) {
    if (part === ".") continue;
    if (part === "..") {
      if (out.length > 1) out.pop();
      continue;
    }
    out.push(part);
  }
  return out.join(S);
}
function loadScript(src) {
  return new Promise((res, rej) => {
    const s = document.createElement("script");
    s.src = src;
    s.onload = res;
    s.onerror = rej;
    document.head.appendChild(s);
  });
}
