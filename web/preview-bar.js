// The browser side of the preview: the pages the user has been to, the suggestions under the address, and the page of a new tab.
// Loaded with preview.js. Everything shown is put in the page with textContent only.
(function () {
  "use strict";
  const KEPT = 40,
    SHOWN = 6,
    ICONS_KEPT = 60;
  const hostOf = u => (/^https?:\/\/([^/?#]+)/i.exec(u) || ["", ""])[1].toLowerCase();
  const short = u => u.replace(/^https?:\/\/(www\.)?/i, "").replace(/\/$/, "");
  const mk = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt != null) e.textContent = txt;
    return e;
  };

  // ---------------- pages the user has been to ----------------
  const list = () => {
    const l = store.get("preview.recent", []);
    return Array.isArray(l) ? l.filter(x => x && typeof x.u === "string" && /^https?:/.test(x.u)) : [];
  };
  // u comes without what can hold a key (previewPlainUrl)
  function visited(u, title) {
    if (!/^https?:/.test(u) || /^https:\/\/www\.google\.com\/search/.test(u)) return;
    const l = list();
    let t = String(title || "").slice(0, 120);
    // a page without a title has its address as one, and that can hold a key
    if (/[?#=]/.test(t) || t.toLowerCase().includes(hostOf(u))) t = "";
    if (l[0] && l[0].u === u && l[0].t === t) return;
    store.set("preview.recent", [{ u, t }, ...l.filter(x => x.u !== u)].slice(0, KEPT));
  }
  const forget = u => store.set("preview.recent", u ? list().filter(x => x.u !== u) : []);

  // ---------------- pictures of the sites ----------------
  const icons = new Map(); // by host, in memory only
  function keepIcon(url, picture) {
    const h = hostOf(url);
    if (!h || !/^data:image\/png;base64,/.test(picture) || icons.get(h) === picture) return false;
    icons.delete(h);
    icons.set(h, picture);
    if (icons.size > ICONS_KEPT) icons.delete(icons.keys().next().value);
    return true;
  }
  const iconOf = url => icons.get(hostOf(url)) || "";
  function iconEl(url, other) {
    const src = iconOf(url);
    if (!src) {
      const s = mk("i", "pvic");
      s.innerHTML = svg(other || "globe");
      return s;
    }
    const i = mk("img", "pvic");
    i.src = src;
    i.alt = "";
    return i;
  }

  // ---------------- what fits to the words in the address box ----------------
  const live = () =>
    (window.previewSeen ? previewSeen() : [])
      .filter(x => isLocalLink(x.url))
      .map(x => ({ url: x.url, title: short(x.url), sub: x.name, icon: "desktop" }));
  function suggest(text) {
    const q = text
      .trim()
      .toLowerCase()
      .replace(/^https?:\/\/(www\.)?/, "");
    const all = [
      ...live(),
      ...list().map(x => ({ url: x.u, title: x.t || short(x.u), sub: short(x.u), icon: "clock" })),
    ];
    const seen = new Set(),
      hit = [];
    // the address that begins with it comes first
    for (const starts of [true, false])
      for (const x of all) {
        const a = short(x.url).toLowerCase();
        if (seen.has(x.url) || !(starts ? a.startsWith(q) : a.includes(q) || x.title.toLowerCase().includes(q)))
          continue;
        seen.add(x.url);
        hit.push(x);
      }
    const o = hit.slice(0, SHOWN);
    if (!q) return o;
    const s = previewSearch(text);
    if (s) o.unshift({ url: s, title: text.trim(), sub: "Search with Google", icon: "search" });
    else o.unshift({ typed: text.trim(), title: text.trim(), sub: "Open", icon: "globe" });
    return o;
  }

  // The list lies over the page, so it is a child of the body: that is how the pane knows to show a picture of the page under it.
  function attach(input, box, go) {
    let pop = null,
      rows = [],
      at = -1;
    const close = () => {
      if (pop) pop.remove();
      pop = null;
      rows = [];
      at = -1;
      input.setAttribute("aria-expanded", "false");
      input.removeAttribute("aria-activedescendant");
    };
    const mark = i => {
      at = i;
      [...pop.children].forEach((r, n) => {
        r.classList.toggle("on", n === i);
        r.setAttribute("aria-selected", String(n === i));
      });
      if (i < 0) input.removeAttribute("aria-activedescendant");
      else input.setAttribute("aria-activedescendant", pop.children[i].id);
    };
    const open = () => {
      rows = suggest(input.value);
      if (!rows.length) return close();
      if (!pop) {
        pop = mk("div", "pvsug");
        pop.id = "pvsug";
        pop.setAttribute("role", "listbox");
        pop.setAttribute("aria-label", "Suggestions");
        pop.onmousedown = e => e.preventDefault(); // the address keeps the keyboard
        document.body.appendChild(pop);
      }
      pop.textContent = "";
      rows.forEach((x, i) => {
        const r = mk("div", "pvsr");
        r.id = "pvsug" + i;
        r.setAttribute("role", "option");
        r.append(
          x.icon === "search" ? iconEl("", "search") : iconEl(x.url || "", x.icon),
          mk("span", "a", x.title),
          mk("span", "b", x.sub),
        );
        r.onclick = () => take(i);
        pop.appendChild(r);
      });
      const q = box.getBoundingClientRect(),
        w = Math.min(Math.max(q.width, 300), innerWidth - 16);
      pop.style.left = Math.max(8, Math.min(q.left, innerWidth - w - 8)) + "px";
      pop.style.top = q.bottom + 4 + "px";
      pop.style.width = w + "px";
      input.setAttribute("aria-expanded", "true");
      mark(input.value.trim() ? 0 : -1);
    };
    const take = i => {
      const x = rows[i];
      close();
      if (x) go(x.url || x.typed, !!x.typed || x.icon === "search");
    };
    input.setAttribute("role", "combobox");
    input.setAttribute("aria-autocomplete", "list");
    input.setAttribute("aria-controls", "pvsug");
    input.setAttribute("aria-expanded", "false");
    return {
      open,
      close,
      // true: the key was for the list
      key(e) {
        if (e.key === "ArrowDown" || e.key === "ArrowUp") {
          if (!pop) open();
          else mark((at + (e.key === "ArrowDown" ? 1 : -1) + rows.length) % rows.length);
          return true;
        }
        if (e.key === "Escape" && pop) {
          close();
          return true;
        }
        if (e.key === "Enter" && pop && at > 0) {
          take(at);
          return true;
        }
        return false;
      },
    };
  }

  // ---------------- the page of a new tab ----------------
  function start(box, go, secret, incognito) {
    const here = live(),
      been = (secret ? [] : list()).filter(x => !here.some(h => h.url === x.u)).slice(0, 8);
    box.textContent = "";
    if (secret) {
      const p = mk("div", "pvsecret");
      p.innerHTML = svg("incognito");
      p.append(
        mk("b", null, "Incognito tab"),
        mk(
          "span",
          null,
          "It starts without any sign-in and forgets everything when you close it. Good for a fresh test.",
        ),
      );
      box.appendChild(p);
    }
    const setup = !secret && window.browserSetup && browserSetup();
    if (setup) box.appendChild(setup);
    const part = (name, rows, clear) => {
      if (!rows.length) return;
      const h = mk("div", "pvsh");
      h.appendChild(mk("h3", null, name));
      if (clear) {
        const c = mk("button", "pvclr", "Clear");
        c.title = "Forget these pages";
        c.onclick = () => {
          forget();
          start(box, go, secret, incognito);
        };
        h.appendChild(c);
      }
      const g = mk("div", "pvgrid");
      for (const x of rows) {
        const cell = mk("div", "pvcell"),
          b = mk("button", "pvgo"),
          t = mk("span", "w");
        t.append(mk("span", "a", x.title), mk("span", "b", x.sub));
        b.append(iconEl(x.url, x.icon), t);
        b.title = x.url;
        b.onclick = () => go(x.url);
        cell.appendChild(b);
        if (clear) {
          const d = mk("button", "pvdel", "×");
          d.title = "Remove";
          d.setAttribute("aria-label", "Remove " + x.title);
          d.onclick = () => {
            forget(x.url);
            start(box, go, secret, incognito);
          };
          cell.appendChild(d);
        }
        g.appendChild(cell);
      }
      box.append(h, g);
    };
    part("Running on this computer", here);
    part(
      "Recently opened",
      been.map(x => ({
        url: x.u,
        title: x.t || short(x.u),
        sub: x.t ? short(x.u) : isLocalLink(x.u) ? "On this computer" : "Website",
        icon: isLocalLink(x.u) ? "desktop" : "globe",
      })),
      true,
    );
    box.appendChild(
      mk(
        "p",
        "pvhint",
        here.length || been.length
          ? "Type an address or a search above."
          : secret
            ? "Type an address or a search above."
            : "Type an address or a search above. 5173 opens localhost:5173. Pages you open, and servers that your sessions start, appear here.",
      ),
    );
    if (!secret && incognito && !Os.mac) {
      const b = mk("button", "pvinc");
      b.innerHTML = svg("incognito");
      b.append(mk("span", null, "New incognito tab"));
      b.title = "Starts without any sign-in and forgets everything when you close it";
      b.onclick = incognito;
      box.appendChild(b);
    }
  }

  window.PvBar = { visited, forget, list, keepIcon, iconOf, iconEl, suggest, attach, start, short, hostOf };
})();
