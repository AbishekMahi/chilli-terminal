// "chilli-cli preview audit": what a tester looks for in a page at its size now. It runs in a script world of its own, only
// reads, and never tells what was typed into a field (app/PreviewAudit.cs).
(() => {
  "use strict";
  const MOST = 60, // findings
    EACH = 8, // of one kind
    NODES = 20000,
    MS = 3000;

  globalThis.chilliAudit = () => {
    const end = performance.now() + MS,
      found = [],
      many = new Map(),
      wide = document.documentElement.clientWidth;
    const name = e => {
      let s = e.localName;
      if (e.id) s += "#" + e.id;
      else if (typeof e.className === "string" && e.className.trim())
        s += "." + e.className.trim().split(/\s+/).slice(0, 2).join(".");
      return s.slice(0, 120);
    };
    const add = (what, e, more) => {
      const n = (many.get(what) || 0) + 1;
      many.set(what, n);
      if (n <= EACH && found.length < MOST)
        found.push({ what, where: (e ? name(e) : "") + (more ? (e ? ": " : "") + String(more).slice(0, 160) : "") });
    };
    const seen = e => {
      const r = e.getBoundingClientRect();
      return r.width > 0 && r.height > 0 && e.checkVisibility?.({ visibilityProperty: true }) !== false;
    };
    const labelOf = e => {
      const by = (e.getAttribute("aria-labelledby") || "")
        .split(/\s+/)
        .map(id => (id && document.getElementById(id)?.textContent) || "")
        .join(" ");
      const pic = [...e.querySelectorAll("img[alt], [aria-label], svg title")]
        .map(x => x.getAttribute("alt") || x.getAttribute("aria-label") || x.textContent)
        .join(" ");
      return [e.getAttribute("aria-label"), by, e.title, e.textContent, pic].join(" ").trim();
    };

    if (!document.title.trim()) add("the page has no title");
    if (!document.documentElement.lang) add("the page does not name its language (lang)");
    if (!document.querySelector("meta[name=viewport]")) add("no viewport for phones (meta viewport)");
    if (!document.querySelector("h1, [role=heading][aria-level='1']")) add("the page has no main heading (h1)");

    const ids = new Set(),
      over = document.documentElement.scrollWidth > wide + 1;
    if (over)
      add("the page is wider than the window", null, document.documentElement.scrollWidth + " of " + wide + " px");
    let n = 0;
    for (const e of document.querySelectorAll("body *")) {
      if (++n > NODES || (n % 200 === 0 && performance.now() > end)) {
        add("the page is very large, so only its first part was checked");
        break;
      }
      if (e.id) {
        if (ids.has(e.id)) add("the same id twice", e);
        ids.add(e.id);
      }
      const tag = e.localName;
      if (tag === "img") {
        if (e.complete && e.getAttribute("src") && !e.naturalWidth) add("a picture that does not load", e);
        if (!e.hasAttribute("alt") && seen(e)) add("a picture without a text for the blind (alt)", e);
        continue;
      }
      const button = tag === "button" || e.getAttribute("role") === "button" || (tag === "a" && e.hasAttribute("href"));
      if (button && seen(e)) {
        if (!labelOf(e)) add("a button or link without a name", e);
        const r = e.getBoundingClientRect();
        if (wide <= 600 && tag !== "a" && (r.width < 24 || r.height < 24))
          add("too small for a finger", e, Math.round(r.width) + " x " + Math.round(r.height) + " px");
      } else if (
        /^(input|select|textarea)$/.test(tag) &&
        !/^(hidden|submit|button|reset|image)$/.test(e.type) &&
        seen(e)
      ) {
        if (!e.labels?.length && !e.getAttribute("aria-label") && !e.getAttribute("aria-labelledby") && !e.title)
          add("a field without a label", e);
      }
      if (over) {
        const r = e.getBoundingClientRect();
        // the innermost ones: they push the page apart
        if (r.right > wide + 1 && r.width > 0 && !e.firstElementChild && seen(e))
          add("sticks out on the right", e, Math.round(r.right - wide) + " px");
      }
    }
    for (const [what, count] of many) if (count > EACH) found.push({ what, where: "and " + (count - EACH) + " more" });
    return JSON.stringify({ w: wide, h: innerHeight, found });
  };
})();
