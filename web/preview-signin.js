// Staying signed in to the preview and importing sign-ins from a file: the questions, the site list and Settings > Preview.
// Loaded on first use (preview-boot.js withSignin). The window does the work (app/PreviewSignin.cs); this page only ever gets
// site names and counts, never a cookie's name or value. All text goes in with textContent.
(function () {
  "use strict";
  const mk = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt != null) e.textContent = txt;
    return e;
  };
  const send = o => J(Object.assign({ t: "preview", sid: active ? active.id : 0 }, o)),
    st = () => window.pvHost || {};
  const n = (c, one, many) => c + " " + (c === 1 ? one : many);
  const S = {};

  S.askKeep = function (on, sites) {
    if (!!st().keep === on && !sites) return;
    if (on)
      choose(
        "Stay signed in?",
        osT(
          "The preview then keeps your sign-ins on websites and on pages of this PC when you close it, like a browser of its own, for all sessions. You sign in once more; pages that are open load again. It uses about 60 MB more memory while it is open. Agents that you allowed to use the browser can use these sites as you, but never get your cookies. Other programs that run as you could read what is kept. You can delete it at any time. Google may refuse a sign-in in a built-in browser.",
        ),
        [
          ["Cancel", null],
          ["Stay signed in", "go", () => send({ op: "keep", on: true })],
        ],
      );
    else
      askSafe(
        "Stop staying signed in?",
        osT(
          "The sign-ins and site data that the preview saved are deleted from this PC. You will need to sign in again.",
        ),
        [
          ["Cancel", null],
          ["Turn off and delete", "danger", () => send({ op: "keep", on: false })],
        ],
      );
  };
  S.askForget = function () {
    const k = st().keep;
    askSafe(
      k ? "Delete saved sign-ins?" : "Forget the imported sign-ins?",
      k
        ? osT(
            'All sign-ins and site data that the preview saved are deleted from this PC. You will need to sign in again. "Stay signed in" stays on for new sign-ins.',
          )
        : "The preview forgets every sign-in now and loads the page again.",
      [
        ["Cancel", null],
        [k ? "Delete sign-ins" : "Forget sign-ins", "danger", () => send({ op: "forget" })],
      ],
    );
  };
  S.askImport = function () {
    choose(
      "Import sign-ins from a file?",
      osT(
        "Export the cookies of one site from your browser with a cookie extension (cookies.txt or JSON), then choose that file here. Chilli reads it once and keeps no copy. It only works for sites the preview can open: this PC, and sites you added to preview.allowHosts.",
      ),
      [
        ["Cancel", null],
        ["Choose file…", "go", () => send({ op: "importPick" })],
      ],
    );
  };

  // which sites? checkboxes for the sites the preview may open; the others are only named
  function pick(o) {
    const old = $("#cfm");
    if (old) old.remove();
    const good = o.sites.filter(s => s.ok),
      rest = o.sites.filter(s => !s.ok);
    if (!good.length) {
      send({ op: "importCancel" });
      return choose(
        "Nothing to import",
        osT(
          "This file has no sign-ins for a site the preview can open. That is this PC (localhost), and sites you added to preview.allowHosts. The file can still sign anyone in as you: delete it if you do not need it.",
        ),
        [["Close", "go", null]],
      );
    }
    const w = mk("div", "cfm"),
      b = mk("div", "cfb pvimp"),
      list = mk("div", "pvsites"),
      row = mk("div", "cfr"),
      sel = new Set(good.length === 1 ? [good[0].host] : []);
    w.id = "cfm";
    w.setAttribute("role", "dialog");
    w.setAttribute("aria-modal", "true");
    w.setAttribute("aria-label", "Import sign-ins");
    const go = mk("button", "pill go", "Import"),
      no = mk("button", "pill", "Cancel");
    const upd = () => {
      go.disabled = !sel.size;
      go.textContent = sel.size ? "Import " + n(sel.size, "site", "sites") : "Import";
    };
    for (const s of good) {
      const l = mk("label", "pvsite"),
        i = mk("input");
      i.type = "checkbox";
      i.checked = sel.has(s.host);
      i.onchange = () => {
        i.checked ? sel.add(s.host) : sel.delete(s.host);
        upd();
      };
      const h = mk("span", "h", s.host);
      h.title = s.host;
      l.append(i, h, mk("small", "", n(s.count, "cookie", "cookies")));
      list.appendChild(l);
    }
    b.append(
      mk("h4", "", "Import sign-ins for which sites?"),
      mk("p", "", "From " + o.file + osT(". A sign-in for localhost is used by every site on this PC, on every port.")),
      list,
    );
    const notes = [];
    if (rest.length) {
      const names = rest
          .slice(0, 5)
          .map(s => s.host)
          .join(", "),
        c = rest.length + (o.more || 0);
      notes.push(
        n(c, "other site is", "other sites are") +
          " left out, the preview cannot open " +
          (c === 1 ? "it" : "them") +
          ": " +
          names +
          (c > 5 ? " …" : "") +
          ".",
      );
    }
    if (o.expired) notes.push(n(o.expired, "cookie is", "cookies are") + " out of date and left out.");
    if (o.bad) notes.push(n(o.bad, "entry is", "entries are") + " damaged and left out.");
    notes.push(
      o.keep ? "The sign-ins stay until you delete them." : "The sign-ins are forgotten when you close the preview.",
    );
    b.appendChild(mk("p", "pvnote", notes.join(" ")));
    const done = () => {
        document.removeEventListener("keydown", key, true);
        w.remove();
      },
      cancel = () => {
        done();
        send({ op: "importCancel" });
        if (active && !V.path) termFocus();
      };
    const key = e => {
      if (e.key === "Escape") {
        e.preventDefault();
        e.stopPropagation();
        cancel();
      } else if (e.key === "Tab") {
        const f = [...b.querySelectorAll("input,button:not([disabled])")],
          i = f.indexOf(document.activeElement);
        e.preventDefault();
        f[(i + (e.shiftKey ? -1 : 1) + f.length) % f.length].focus();
      }
    };
    no.onclick = cancel;
    go.onclick = () => {
      done();
      openPreview();
      send({ op: "importGo", id: o.id, hosts: [...sel] });
    };
    row.append(no, go);
    b.appendChild(row);
    w.appendChild(b);
    document.body.appendChild(w);
    document.addEventListener("keydown", key, true);
    upd();
    (sel.size ? go : list.querySelector("input")).focus();
  }

  S.onHost = function (o) {
    if (o.ev === "import") pick(o);
    else if (o.ev === "importFailed") choose("Nothing was imported", o.why, [["Close", "go", null]]);
    else if (o.ev === "imported") {
      const t =
        (o.added
          ? "Imported " + n(o.added, "cookie", "cookies") + " for " + n(o.sites, "site", "sites") + "."
          : "The preview did not accept any of these cookies.") +
        (o.added && o.failed ? " " + o.failed + " not accepted." : "") +
        (o.left ? " The page that was open is closed, because you did not open it yourself." : "") +
        " Now delete the file " +
        o.file +
        ": anyone who has it can sign in as you.";
      withPreview().then(P => P.remind(t, [["Show the file", () => send({ op: "importReveal" })]]));
    } else if (o.ev === "signins")
      toast(
        o.ok
          ? o.done === "on"
            ? "The preview stays signed in from now on"
            : o.done === "off"
              ? "Saved sign-ins deleted. The preview forgets everything on close again"
              : "Sign-ins deleted"
          : o.why,
        o.ok ? "ok" : "err",
      );
  };

  // Settings > Preview
  S.page = function (w) {
    w.textContent = "";
    const s = st();
    const row = (label, desc, c) => {
      const r = mk("div", "sr"),
        t = mk("div", "stx");
      t.append(mk("b", "", label), mk("small", "", desc));
      r.append(t, c);
      w.appendChild(r);
    };
    const btn = (l, fn, off) => {
      const b = mk("button", "pill", l);
      b.onclick = fn;
      b.disabled = !!off;
      return b;
    };
    w.appendChild(mk("h3", "", "Links"));
    const sel = mk("select");
    for (const [v, l] of [
      ["preview", "The preview"],
      ["browser", "Your browser"],
    ]) {
      const o = mk("option", null, l);
      o.value = v;
      sel.appendChild(o);
    }
    sel.value = CFG.preview && CFG.preview.openLinks === "browser" ? "browser" : "preview";
    sel.setAttribute("aria-label", "Open localhost links in");
    sel.onchange = () => setPrefExt("preview.openLinks", sel.value);
    row(
      "Open localhost links in",
      osT(
        "Links to this PC in sessions, files and the activity view. Ctrl+click opens the other one; right-click shows both. Other links always open in your browser.",
      ),
      sel,
    );
    w.appendChild(mk("h3", "", "Agents"));
    row(
      "Agents may use the browser in every session",
      "Claude and other agents open websites, read, click and type without asking again. You can still turn it off in one session",
      browserSwitch("always", "Agents may use the browser in every session"),
    );
    row(
      "Show the cursor of agents",
      "While an agent uses a page, you see its cursor, its clicks and a frame in the colour of your theme. The pictures that it takes stay clean",
      keptSwitch("preview.cursor", "Show the cursor of agents"),
    );
    row(
      "Ask before an agent does something that counts",
      "On websites you are asked before an agent clicks a button that buys, deletes, sends or gives access. It goes by the words on the button, so look at the page when it matters. Not asked: pages of this computer, and incognito tabs of agents",
      keptSwitch("preview.ask", "Ask before an agent does something that counts"),
    );
    w.appendChild(mk("h3", "", "Pages of this computer"));
    row(
      "Files from other sites",
      "Pictures, fonts and scripts that your page takes from the internet load as in any browser. Your own network stays blocked. Counts from the next time a page loads",
      browserSwitch("sites", "Files from other sites"),
    );
    if (!Os.mac) {
      w.appendChild(mk("h3", "", "Speed"));
      row(
        "Smooth pages",
        "Draws with the graphics card, so pages scroll smoothly. Uses about 190 MB more memory. Close and reopen the window to apply",
        browserSwitch("gpu", "Smooth pages"),
      );
    }
    w.appendChild(mk("h3", "", "Sign-ins"));
    const sw = mk("button", "tg" + (s.keep ? " on" : ""));
    sw.appendChild(mk("i"));
    sw.setAttribute("role", "switch");
    sw.setAttribute("aria-checked", String(!!s.keep));
    sw.setAttribute("aria-label", "Stay signed in");
    sw.disabled = !!s.busy;
    sw.onclick = () => S.askKeep(!s.keep);
    row(
      "Stay signed in",
      osT(
        "Off: the preview forgets everything when you close it. On: it stays signed in on websites and pages of this PC, like a browser of its own. Incognito tabs never keep anything.",
      ) + (Os.mac ? " Needs macOS 14 or newer." : ""),
      sw,
    );
    if (s.keep && s.keepWeb === false)
      row(
        "On websites too",
        "You turned this on for pages of this PC. Websites are still forgotten when you close them.",
        btn("Turn on…", () => S.askKeep(true, true), s.busy),
      );
    // WebKit neither saves passwords for other programs nor takes a file here
    if (s.keep && !Os.mac) {
      const pw = mk("button", "tg" + (s.passwords ? " on" : ""));
      pw.appendChild(mk("i"));
      pw.setAttribute("role", "switch");
      pw.setAttribute("aria-checked", String(!!s.passwords));
      pw.setAttribute("aria-label", "Offer to save passwords");
      pw.onclick = () =>
        s.passwords
          ? send({ op: "passwords", on: false })
          : askSafe(
              "Offer to save passwords?",
              osT(
                "When you sign in on a website, the preview asks whether it should remember the password, and fills it in next time. The passwords stay in the preview on this PC. An agent that you allowed to use the browser can sign in with a password that is filled in, and a page could show it. Staying signed in works without this.",
              ),
              [
                ["Cancel", null],
                ["Offer to save", "go", () => send({ op: "passwords", on: true })],
              ],
            );
      row(
        "Offer to save passwords",
        "Off is safer when agents use the browser. Turning it off keeps the saved ones until you delete the saved sign-ins.",
        pw,
      );
    }
    row(
      "Import from a file",
      "Use a sign-in you exported from your browser. Chilli never reads your browsers itself.",
      btn("Import…", S.askImport, s.busy),
    );
    if (s.keep || s.imported)
      row(
        s.keep ? "Saved sign-ins" : "Imported sign-ins",
        s.keep
          ? osT("Deletes everything the preview saved, from this PC.")
          : "Forgets them now, without waiting for you to close the preview.",
        btn(s.keep ? "Delete…" : "Forget…", S.askForget, s.busy),
      );
    w.appendChild(
      mk(
        "p",
        "note",
        osT(
          "While a page of this PC is signed in, agents cannot see it unless you allow it in the preview. They never get your cookies.",
        ),
      ),
    );
  };
  window.PvSign = S;
})();
