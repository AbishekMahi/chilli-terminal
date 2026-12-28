// Links in a terminal, printed as text or as a hyperlink whose text can say something else. Both go the same way: this computer to the
// preview, other addresses to the browser, file:/// to the viewer, everything else is refused with the reason.
// linkCheck and shownHosts are pure (tests/test-links.js). termLinks.linkHandler is needed: xterm's own opens an empty window.
(function (root) {
  "use strict";
  const node = typeof module !== "undefined" && module.exports;
  const clean = node ? require("./safe.js").cleanText : root.cleanText,
    osT = node ? s => s : root.osT;
  // exactly this computer, nothing that only looks like it (localhost.evil.com, localhost@evil.com, localhost:80\@evil.com)
  const LOCAL =
    /^https?:\/\/(?:localhost|(?:[a-z0-9_-]+\.)+localhost|127(?:\.\d{1,3}){3}|\[::1\])(?::\d{1,5})?(?=[\/?#]|$)/i;
  const isLocalLink = u => typeof u === "string" && u.length <= 2048 && /^[\x21-\x7e]+$/.test(u) && LOCAL.test(u);
  const bare = h =>
    h
      .toLowerCase()
      .replace(/^www\./, "")
      .replace(/\.$/, "");
  // file names that look like a domain, such as "run.sh", are no address
  const FILEISH =
    /\.(?:md|rs|sh|py|js|ts|cc|pl|ps|so|zip|mov|java|cs|go|css|html?|json|ya?ml|toml|txt|log|lock|tsx|jsx|vue|sql|xml)$/i;
  // the hosts a text names: every address in it, or all of it when it is written like one ("bank.com/login")
  function shownHosts(text) {
    const s = clean(String(text || ""), 4096).trim(),
      o = [];
    for (const m of s.match(/https?:\/\/[^\s<>"'`]+/gi) || []) {
      try {
        o.push(bare(new URL(m).hostname));
      } catch (e) {
        o.push("?");
      }
    }
    if (!o.length) {
      const m =
        /^(localhost|(?:[^\s\/?#:@.]+\.)+[^\s\/?#:@.\d]{2,}|\d{1,3}(?:\.\d{1,3}){3})(?::\d{1,5})?([\/?#]\S*)?$/i.exec(
          s,
        );
      if (m && (m[2] || !FILEISH.test(m[1]))) {
        try {
          o.push(bare(new URL("http://" + m[1]).hostname));
        } catch (e) {
          // not an address
        }
      }
    }
    return [...new Set(o)];
  }
  // {kind: "local"|"web"|"file"|"no", url, why, says, host}; says = the text names this other host, so ask first
  function linkCheck(uri, shown) {
    const no = why => ({ kind: "no", url: "", why });
    const raw = String(uri || "");
    if (!raw || raw.length > 4096) return no(raw ? "the address is too long" : "the link is empty");
    const sch = (/^([a-z][a-z0-9+.-]*):/i.exec(raw) || [])[1];
    if (!sch) return no("it is not a full address");
    let kind,
      host = "",
      url = raw;
    if (/^file$/i.test(sch)) kind = "file";
    else if (!/^https?$/i.test(sch))
      return no('only web addresses (http, https) and files open from here, this is "' + clean(sch, 30) + ':"');
    else {
      const auth = (/^https?:\/\/([^\/?#]*)/i.exec(raw) || [])[1];
      if (!auth) return no("it is not a full address");
      if (auth.includes("@")) return no("there is a user name in the address, which can hide where it really goes");
      if (/[\\%\s\x00-\x1f]/.test(auth)) return no("the address has odd characters in the site name");
      try {
        const u = new URL(raw);
        host = u.hostname;
        url = u.href;
      } catch (e) {
        return no("the address is not valid");
      }
      kind = isLocalLink(raw) ? "local" : "web";
    }
    const other = shownHosts(shown).find(h => h !== bare(host));
    return { kind, url, why: "", host, says: other || "" };
  }
  // The same for text from another machine. Its "localhost" is that machine; r.here = the link would open something on this computer
  // instead, so it is never opened without saying so. A file link names a file there and is refused.
  const HERE =
    /^(?:(?:[^\s\/]+\.)?localhost|127(?:\.\d+){3}|0\.0\.0\.0|\[::1?\]|\[::ffff:(?:7f[0-9a-f]{2}:[0-9a-f]{1,4}|0:0)\])\.?$/i;
  function linkFar(uri, shown) {
    const r = linkCheck(uri, shown);
    if (r.kind === "file") return { kind: "no", url: "", why: "it names a file on the other machine" };
    return r.kind !== "no" && HERE.test(r.host) ? Object.assign(r, { here: true }) : r;
  }
  const api = { isLocalLink, shownHosts, linkCheck, linkFar };
  if (node) {
    module.exports = api;
    return;
  }
  Object.assign(root, api);

  const tabOf = ev => {
    const n = ev && ev.target;
    return n && n.closest ? tabs.find(t => t.el.contains(n)) : null;
  };
  // the viewer shows a file of a machine
  const farFile = () => typeof V !== "undefined" && MPath.is(V.path) && MPath.parse(V.path);
  const planFor = (t, uri, shown) => (t && t.machine ? linkFar(uri, shown) : linkCheck(uri, shown));
  // the program in the session uses the mouse
  const mouseOn = t => {
    try {
      return t.term.modes.mouseTrackingMode !== "none";
    } catch (e) {
      return false;
    }
  };
  // the text of the hyperlink under the mouse, over all rows it covers
  function shownText(term, uri, range) {
    const b = term.buffer.active;
    const row = y => {
      const l = b.getLine(y);
      if (!l) return "";
      let s = "";
      for (let x = 0; x < l.length; x++) {
        const c = l.getCell(x),
          id = c && c.extended && c.extended.urlId;
        if (!id) continue;
        const d = term._core._oscLinkService.getLinkData(id);
        if (d && d.uri === uri) s += c.getChars() || (c.getWidth() ? " " : "");
      }
      return s;
    };
    const y0 = range.start.y - 1;
    try {
      let s = row(y0);
      if (s) {
        for (let y = y0 - 1, p; y >= y0 - 12 && (p = row(y)); y--) s = p.trimEnd() + s.trimStart();
        for (let y = y0 + 1, p; y <= y0 + 12 && (p = row(y)); y++) s = s.trimEnd() + p.trimStart();
        return s;
      }
    } catch (e) {
      // the row is gone: the caller asks with the address itself
    }
    const l = b.getLine(y0);
    return l ? l.translateToString(true, range.start.x - 1, range.end.x) : "";
  }
  function tip(t, uri, shown) {
    const r = planFor(t, uri, shown);
    t.overLink = r;
    const how = mouseOn(t) && r.kind !== "file" ? osT("Ctrl+click") : "Click";
    t.el.title =
      clean(r.url || uri, 2000) +
      "\n" +
      (r.kind === "no"
        ? "Does not open: " + r.why
        : r.here
          ? FARTIP
          : r.kind === "local"
            ? localTip(how === "Click")
            : r.kind === "web"
              ? how + ": open in your browser"
              : "Click: open in the viewer");
  }
  // a localhost link opens where Settings > Preview says, with Ctrl in the other place
  const toPreview = () => !(CFG.preview && CFG.preview.openLinks === "browser") && !!window.openPreview;
  function localTip(click) {
    const a = toPreview() ? ["in the preview", "in your browser"] : ["in your browser", "in the preview"];
    return click ? "Click: open " + a[0] + osT(" · Ctrl+click: ") + a[1] : osT("Ctrl+click: open ") + a[0];
  }
  // r = linkCheck(...) of kind local or web. The program opens window.open in the normal browser.
  function openLink(r, other) {
    if (r.kind === "local" && toPreview() !== !!other && window.openPreview) openPreview(r.url);
    else window.open(r.url, "_blank");
  }
  const FARTIP = osT("This address is on the other machine, not on this PC. Chilli asks before it opens it here");
  function askHere(r, mid, go) {
    const n = Machines.nameOf(mid) || "the other machine";
    askSafe(
      "This address is on " + n,
      (r.says ? "The text says " + clean(r.says, 120) + ". " : "") +
        clean(r.url, 600) +
        " was written by " +
        n +
        osT(
          ", where it means that machine itself. Opened here, it shows whatever runs on this PC at that address, which is something else.",
        ),
      [
        ["Cancel", null],
        [osT("Open on this PC"), "go", go],
      ],
    );
  }
  // the menu of a link to a site
  function linkMenu(e, r, mid) {
    const m = $("#menu");
    m.textContent = "";
    const add = (l, fn) => {
      const d = document.createElement("div");
      d.textContent = l;
      d.onclick = () => {
        m.classList.remove("on");
        fn();
      };
      m.appendChild(d);
    };
    if (mid) add(osT("Open on this PC…"), () => askHere(r, mid, () => openLink(r)));
    else {
      add("Open in the preview", () => openPreview(r.url, { typed: r.kind === "web" }));
      add("Open in your browser", () => window.open(r.url, "_blank"));
    }
    add("Copy address", () => {
      navigator.clipboard.writeText(r.url);
      toast("Address copied", "ok");
    });
    m.style.bottom = "";
    m.style.left = Math.max(4, Math.min(e.clientX, innerWidth - 216)) + "px";
    m.style.top = Math.max(4, Math.min(e.clientY, innerHeight - 120)) + "px";
    m.classList.add("on");
  }
  // localhost links in our own pages: the same clicks and menu
  function pageLink(e) {
    const a = e.target && e.target.closest && e.target.closest("a[href]");
    if (!a) return null;
    const h = a.getAttribute("href") || "",
      f = farFile();
    if (f && a.closest("#view")) {
      const r = linkFar(h, a.textContent);
      return r.here ? Object.assign(r, { mid: f.mid }) : null;
    }
    // written by a model: the text of a link may name another place than its address
    if (a.closest("#chat")) {
      const r = linkCheck(h, a.textContent);
      return r.kind === "web" || r.kind === "local" ? r : null;
    }
    if (!isLocalLink(h)) return null;
    const r = linkCheck(h, a.textContent);
    return r.kind === "local" ? r : null;
  }
  document.addEventListener(
    "click",
    e => {
      const r = pageLink(e);
      if (!r) return;
      e.preventDefault();
      e.stopPropagation();
      const go = () => openLink(r, e.ctrlKey || e.metaKey);
      r.mid ? askHere(r, r.mid, go) : r.says ? askFirst(r, go) : go();
    },
    true,
  );
  // a middle click on a link of a model, or in a file of another machine, would open it without a question
  document.addEventListener(
    "auxclick",
    e => {
      const a = e.button === 1 && e.target && e.target.closest && e.target.closest("a[href]"),
        chat = a && a.closest("#chat"),
        f = a && a.closest("#view") && farFile();
      if (!f && !chat) return;
      e.preventDefault();
      e.stopPropagation();
      if (chat) {
        const r = pageLink(e);
        return void (r && (r.says ? askFirst(r, () => openLink(r)) : openLink(r)));
      }
      const r = linkFar(a.getAttribute("href") || "", a.textContent);
      if (r.here) askHere(r, f.mid, () => openLink(r));
      else if (r.kind === "web") r.says ? askFirst(r, () => openLink(r)) : openLink(r);
    },
    true,
  );
  document.addEventListener(
    "contextmenu",
    e => {
      let r = pageLink(e),
        mid = r && r.mid;
      if (r && r.says && !mid) return;
      if (!r) {
        const t = tabOf(e);
        if (t && t.machine) {
          if (!t.term.hasSelection() && t.overLink && t.overLink.here) {
            r = t.overLink;
            mid = t.machine.mid;
          }
        } else if (
          t &&
          !t.term.hasSelection() &&
          t.overLink &&
          /^(local|web)$/.test(t.overLink.kind) &&
          !t.overLink.says
        )
          r = t.overLink;
      }
      if (r) {
        e.preventDefault();
        e.stopPropagation();
        linkMenu(e, r, mid);
      }
    },
    true,
  );
  // localhost addresses in plain text become links
  const IN_TEXT = /https?:\/\/[^\s'"<>`)]+/gi;
  root.linkLocals = function (el) {
    if (!el || (el.textContent || "").length > 400000) return el;
    const w = document.createTreeWalker(el, NodeFilter.SHOW_TEXT),
      L = [];
    let x;
    while ((x = w.nextNode()) && L.length < 200)
      if (
        x.data.includes("://") &&
        /localhost|127\.|\[::1/i.test(x.data) &&
        !(x.parentElement && x.parentElement.closest("a,button"))
      )
        L.push(x);
    for (const nd of L) {
      const s = nd.data,
        f = document.createDocumentFragment();
      let at = 0,
        m;
      IN_TEXT.lastIndex = 0;
      while ((m = IN_TEXT.exec(s))) {
        if (m[0].length > 2048) continue;
        const u = m[0].replace(/[.,;:!?*\]}]+$/, z =>
          /\[::1$/i.test(m[0].slice(0, -z.length)) && z[0] === "]" ? "]" : "",
        );
        if (!isLocalLink(u)) continue;
        const a = document.createElement("a");
        a.className = "flink";
        a.setAttribute("href", u);
        a.textContent = u;
        a.title = linkTip(u);
        f.append(s.slice(at, m.index), a);
        at = m.index + u.length;
      }
      if (at) {
        f.append(s.slice(at));
        nd.replaceWith(f);
      }
    }
    return el;
  };
  root.linkTip = function (u) {
    if (farFile() && linkFar(u, u).here) return clean(u, 2000) + "\n" + FARTIP;
    const r = linkCheck(u, u);
    return clean(u, 2000) + (r.kind === "local" ? "\n" + localTip(true) : "");
  };
  // a question whose risky answer is last: the keyboard is on Cancel, so a stray Enter does nothing
  root.askSafe = function (t, x, b) {
    choose(t, x, b);
    setTimeout(() => {
      const c = $("#cfm button");
      if (c) c.focus();
    }, 0);
  };
  function askFirst(r, go) {
    askSafe(
      "This link goes somewhere else",
      "The text says " +
        clean(r.says, 120) +
        ", but the link goes to " +
        (r.host ? clean(r.host, 253) : osT("a file on this PC")) +
        ". Full address: " +
        clean(r.url, 600),
      [
        ["Cancel", null],
        ["Open link", "go", go],
      ],
    );
  }
  function follow(ev, uri, shown) {
    const t = tabOf(ev);
    if (!t || (ev.button || 0) !== 0) return;
    const r = planFor(t, uri, shown),
      ctrl = ev.ctrlKey || ev.metaKey,
      mouse = mouseOn(t);
    if (t.term.hasSelection()) return; // the end of selecting text, not a click
    if (r.kind !== "file" && (ev.shiftKey || ev.altKey || (mouse && !ctrl))) return;
    if (r.kind === "no") return toast("Not opened: " + r.why, "err");
    const go = () => {
      if (r.kind === "file") return openLinkPath(uri, t.cwd, ev);
      openLink(r, ctrl && !mouse);
    };
    if (r.here) return askHere(r, t.machine.mid, go);
    if (r.says) return askFirst(r, go);
    go();
  }
  const leave = ev => {
    const t = tabOf(ev);
    for (const x of t ? [t] : tabs) {
      if (x.el.title) x.el.title = "";
      x.overLink = null;
    }
  };
  // A program that uses the mouse (Claude Code in fullscreen) opens links itself. A Ctrl+click that Chilli follows does not go to it
  // too, else the link opens twice. xterm finds the link on this element and reports the mouse to the program on the one around it.
  function watch(el, term) {
    const s = term.element && term.element.querySelector(".xterm-screen");
    if (!s) return;
    s.addEventListener("mousedown", e => {
      const t = tabOf(e);
      if (!t || !t.overLink || e.button !== 0 || !(e.ctrlKey || e.metaKey) || e.shiftKey || e.altKey || !mouseOn(t))
        return;
      e.preventDefault();
      e.stopPropagation();
      termFocus(t);
    });
  }
  root.termLinks = {
    watch,
    // allowNonHttpProtocols: other kinds come to follow(), which says why it refuses them
    linkHandler: {
      allowNonHttpProtocols: true,
      activate: (ev, uri, range) => {
        const t = tabOf(ev);
        if (t) follow(ev, uri, shownText(t.term, uri, range));
      },
      hover: (ev, uri, range) => {
        const t = tabOf(ev);
        if (t) tip(t, uri, shownText(t.term, uri, range));
      },
      leave,
    },
    // addresses printed as plain text
    plain: (ev, uri) => follow(ev, uri, uri),
    plainOptions: {
      hover: (ev, uri) => {
        const t = tabOf(ev);
        if (t) tip(t, uri, uri);
      },
      leave,
    },
  };
})(typeof window !== "undefined" ? window : globalThis);
