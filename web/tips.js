// One tooltip for every `title`, keyboard use of menus and lists (docs/UI-RULES.md sections 6 and 11), and the status bar that
// drops words when it is too full. Loaded last.
// Tooltip: the title is taken off while it shows (else the system draws its own on top) and put back after. Never markup.
// Menu (#menu): Up / Down / Home / End, Enter, Esc. Lists: Tab to the list, then Up / Down, Enter, menu key, F2, Delete.
(function () {
  "use strict";
  const $ = q => document.querySelector(q);
  // ---------------- tooltip ----------------
  const TIP_DELAY_MS = 500;
  const TIP_MAX = 600;
  let box = null,
    cur = null,
    text = "",
    named = false,
    timer = 0;
  function give() {
    if (!cur) return;
    const e = cur;
    cur = null;
    if (named) e.removeAttribute("aria-label");
    if (text && !e.title) e.title = text;
    text = "";
  }
  function take(e) {
    const t = e.title;
    if (!t) return;
    text = t;
    e.title = "";
    named = !e.hasAttribute("aria-label") && !/[A-Za-z]{2}/.test(e.textContent);
    if (named) e.setAttribute("aria-label", t);
  }
  function hide() {
    clearTimeout(timer);
    if (box) box.classList.remove("on");
    give();
  }
  function place() {
    if (!cur || !cur.isConnected || !text.trim()) return hide();
    if (!box) {
      box = document.createElement("div");
      box.id = "tip";
      box.setAttribute("aria-hidden", "true");
      document.body.appendChild(box);
    }
    box.textContent = text.length > TIP_MAX ? text.slice(0, TIP_MAX) + "…" : text;
    box.style.left = box.style.top = "0";
    box.classList.add("on");
    const r = cur.getBoundingClientRect(),
      w = box.offsetWidth,
      h = box.offsetHeight,
      page = document.querySelector(".pvframe"),
      p = page && page.getBoundingClientRect(),
      // the preview hides its page while something lies over it, so a tip of the buttons above it goes up
      over = !!p && r.bottom <= p.top && r.bottom + 6 + h > p.top && r.right > p.left,
      under = r.bottom + 6 + h < innerHeight - 4 && !(over && r.top - h - 6 > 4);
    box.style.left = Math.max(6, Math.min(r.left + Math.min(r.width, 320) / 2 - w / 2, innerWidth - w - 6)) + "px";
    box.style.top = Math.max(4, under ? r.bottom + 6 : r.top - h - 6) + "px";
  }
  function start(e) {
    if (e === cur) return;
    hide();
    if (!e || e.closest(".term")) return;
    cur = e;
    take(e);
    timer = setTimeout(place, TIP_DELAY_MS);
  }
  const titled = n => (n && n.closest ? n.closest("[title]") : null);
  document.addEventListener(
    "mouseover",
    e => {
      if (e.buttons) return;
      if (cur && cur.contains(e.target) && titled(e.target) === null) return;
      let o = titled(e.target);
      if (o && !o.title) o = null;
      if (o === cur && cur) take(cur);
      else start(o);
    },
    true,
  );
  let tabbed = false; // the user moved here with Tab; false when a panel puts the cursor in a box
  for (const n of ["keydown", "mousedown"])
    addEventListener(
      n,
      e => {
        tabbed = e.key === "Tab";
      },
      { capture: true, passive: true },
    );
  document.addEventListener("focusin", e => {
    const o = titled(e.target);
    if (tabbed && o && o === e.target) start(o);
  });
  document.addEventListener("focusout", hide);
  for (const n of ["mousedown", "wheel", "dragstart"])
    document.addEventListener(n, hide, { capture: true, passive: true });
  document.documentElement.addEventListener("mouseleave", hide);
  addEventListener("blur", hide);
  // ---------------- menus ----------------
  const items = () => [...$("#menu").children].filter(d => !d.classList.contains("msep") && d.onclick);
  function kbd(e) {
    hide();
    const m = $("#menu");
    if (!m || !m.classList.contains("on") || $("#cfm")) return;
    const L = items(),
      i = L.findIndex(d => d.classList.contains("kb"));
    let n = -1;
    if (e.key === "ArrowDown") n = i < 0 ? 0 : (i + 1) % L.length;
    else if (e.key === "ArrowUp") n = i <= 0 ? L.length - 1 : i - 1;
    else if (e.key === "Home") n = 0;
    else if (e.key === "End") n = L.length - 1;
    else if (e.key === "Escape" || e.key === "Tab") m.classList.remove("on");
    else if (e.key === "Enter" && i >= 0) L[i].click();
    else return;
    // on the window, before every other listener: this key belongs to the menu, so it is not counted as typing in a session
    e.preventDefault();
    e.stopImmediatePropagation();
    if (n >= 0 && L[n]) {
      if (i >= 0) L[i].classList.remove("kb");
      L[n].classList.add("kb");
      L[n].scrollIntoView({ block: "nearest" });
    }
  }
  addEventListener("keydown", kbd, true);
  {
    const m = $("#menu");
    if (m) {
      m.setAttribute("role", "menu");
      new MutationObserver(() => {
        if (!m.classList.contains("on")) return;
        for (const d of items()) if (!d.hasAttribute("role")) d.setAttribute("role", "menuitem");
      }).observe(m, { attributes: true, attributeFilter: ["class"] });
    }
  }
  // ---------------- lists ----------------
  function listKeys(sel, item, name, more) {
    const L = $(sel);
    if (!L) return;
    let key = null,
      mo = null;
    L.tabIndex = 0;
    L.setAttribute("aria-label", name);
    const all = () => [...L.querySelectorAll(item)],
      id = e => e.dataset.id || e.dataset.k || e.title || e.textContent;
    const find = () => (key == null ? null : all().find(e => id(e) === key) || null);
    const mark = (e, see) => {
      for (const x of L.querySelectorAll(".kb")) if (x !== e) x.classList.remove("kb");
      if (e && !e.classList.contains("kb")) e.classList.add("kb");
      if (e && see) e.scrollIntoView({ block: "nearest", inline: "nearest" });
    };
    const off = () => {
      if (mo) mo.disconnect();
      mo = null;
      mark(null);
    };
    // a redraw keeps the marked row; watched only while the list has the focus
    L.addEventListener("focus", () => {
      if (!L.matches(":focus-visible")) return;
      const e = find() || L.querySelector(item + ".on") || all()[0];
      if (e) {
        key = id(e);
        mark(e, true);
      }
      mo = new MutationObserver(() => {
        const x = find();
        if (x) mark(x);
      });
      mo.observe(L, { childList: true, subtree: true });
    });
    L.addEventListener("blur", off);
    L.addEventListener("keydown", e => {
      if (e.target !== L || e.ctrlKey || e.altKey || e.metaKey) return;
      const A = all(),
        c = find(),
        i = A.indexOf(c);
      let n = null;
      if (e.key === "ArrowDown" || e.key === "ArrowRight") n = A[Math.min(A.length - 1, i + 1)];
      else if (e.key === "ArrowUp" || e.key === "ArrowLeft") n = A[Math.max(0, i - 1)];
      else if (e.key === "Home") n = A[0];
      else if (e.key === "End") n = A[A.length - 1];
      else if (!c) return;
      else if (e.key === "Enter" || e.key === " ") c.click();
      else if (e.key === "ContextMenu" || (e.shiftKey && e.key === "F10")) {
        const r = c.getBoundingClientRect();
        c.dispatchEvent(
          new MouseEvent("contextmenu", {
            bubbles: true,
            cancelable: true,
            clientX: r.left + 24,
            clientY: Math.min(r.bottom, innerHeight - 40),
          }),
        );
      } else if (!(more && more(e.key, c))) return;
      e.preventDefault();
      e.stopPropagation();
      if (n) {
        key = id(n);
        mark(n, true);
      }
    });
  }
  listKeys(
    "#cards",
    ".card,.ghead",
    "Sessions. Arrow keys to choose, Enter to open, F2 to rename, Delete to close",
    (k, c) => {
      if (k === "F2") {
        c.dispatchEvent(new MouseEvent("dblclick", { bubbles: true }));
        return true;
      }
      const t = byId[+c.dataset.id];
      if (k === "Delete" && t) {
        askClose([t], () => closeTab(t));
        return true;
      }
      return false;
    },
  );
  listKeys("#eb", ".row", "Files. Arrow keys to choose, Enter to open");
  listKeys("#np", ".ni", "Notifications. Arrow keys to choose, Enter to go to the session");
  const bell = $("#bBell");
  if (bell)
    bell.addEventListener("click", e => {
      const p = $("#np"),
        byKeyboard = e.detail === 0;
      if (byKeyboard && p && p.classList.contains("on")) p.focus();
    });
  addEventListener(
    "keydown",
    e => {
      const p = $("#np");
      if (e.key === "Escape" && p && p.classList.contains("on")) {
        p.classList.remove("on");
        if (p.contains(document.activeElement)) $("#bBell").focus();
        e.preventDefault();
        e.stopPropagation();
      }
    },
    true,
  );
  window.listKeys = listKeys;
  // ---------------- status bar: drop words step by step when it is too full (rules f1 to f4 in chilli.css) ----------------
  {
    const s = $("#status"),
      L = ["f1", "f2", "f3", "f4"];
    let raf = 0;
    const fit = () => {
      raf = 0;
      s.classList.remove(...L);
      for (const f of L) {
        const kids = [...s.children].filter(e => e.getClientRects().length),
          z = kids[kids.length - 1],
          w = $("#cwdT");
        if (
          !z ||
          (z.getBoundingClientRect().right <= s.getBoundingClientRect().right &&
            (!w || !w.offsetWidth || w.offsetWidth >= Math.min(w.scrollWidth, 120)))
        )
          break;
        s.classList.add(f);
      }
    };
    const ask = () => {
      if (!raf) raf = requestAnimationFrame(fit);
    };
    new ResizeObserver(ask).observe(s);
    new MutationObserver(R => {
      if (R.some(r => r.target !== s || r.type === "childList")) ask();
    }).observe(s, {
      childList: true,
      characterData: true,
      subtree: true,
      attributes: true,
      attributeFilter: ["class"],
    });
  }
})();
