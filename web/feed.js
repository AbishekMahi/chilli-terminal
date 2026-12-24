/* The Files view of a session, in three parts:
   Edited     files Claude changed, with the lines added and removed (from Claude's own record, app/SessionFiles.cs)
   Pictures   the ones you gave Claude, and the ones it took or opened (same record)
   Mentioned  other files named in the session's terminal output */
(function () {
  "use strict";
  const PIECE_CAP = 400000; // characters: a larger piece of output is a replay or a flood, not worth the time
  const SCAN_MS = 250;
  const TEXT_CAP = 64 * 1024; // characters collected between two searches; the newest are kept
  const NAME_CAP = 1024; // longest unfinished name that waits for its end
  const SEEN_CAP = 2000;
  const LIST_CAP = 200;
  const PER_SCAN = 60;
  const CHECK_BATCH = 60;
  const CHECK_DELAY_MS = 500;
  const REFRESH_MS = 3000;
  const REPLY_LIMIT_MS = 2500;
  const EXT =
    /\.(png|jpe?g|gif|webp|bmp|svg|pdf|md|markdown|txt|log|json|jsonl|ya?ml|toml|csv|tsv|xml|html?|css|scss|js|mjs|cjs|jsx|ts|tsx|py|cs|java|go|rs|sql|sh|ps1|bat|cmd|ini|env|lock|zip)$/i;
  const IMG = /\.(png|jpe?g|gif|webp|bmp)$/i;
  const ABS = Os.mac
    ? /(?:~?\/[^\s"'<>|*?`()\[\]{}\\]+|(?:\.{1,2}\/)?(?:[\w.@~-]+\/)+[\w.@-]+\.[A-Za-z0-9]{1,8}|[\w.@-]{1,120}\.(?:md|markdown|png|jpe?g|gif|webp|json|txt|pdf|csv|html|log))/g
    : new RegExp(
        String.raw`(?:[A-Za-z]:[\\\/][^\s"'<>|*?${"`"}()\[\]{}]+|(?:\.{1,2}[\\\/])?(?:[\w.@~-]+[\\\/])+[\w.@-]+\.[A-Za-z0-9]{1,8}|(?<![\w.@-])[\w.@-]{1,120}\.(?:md|markdown|png|jpe?g|gif|webp|json|txt|pdf|csv|html|log))`,
        "g",
      );
  const clean = s =>
    s
      .replace(/[\x1b\u009b][\[\]()#;?]*(?:\d{1,4}(?:;\d{0,4})*)?[\dA-PR-TZcf-nq-uy=><~]/g, " ")
      .replace(/\x1b\][^\x07]*\x07/g, " ");
  const pad = n => String(n).padStart(2, "0");
  const clock = ms => {
    const d = new Date(ms);
    return pad(d.getHours()) + ":" + pad(d.getMinutes()) + ":" + pad(d.getSeconds());
  };
  const dayOf = ms => {
    const d = new Date(ms),
      n = new Date();
    return d.toDateString() === n.toDateString()
      ? "Today"
      : d.toLocaleDateString(undefined, { day: "numeric", month: "short" });
  };

  // Output is collected and searched a few times a second: searching every small piece costs more than drawing it.
  // t.found = {text, waited, cwd, replay, timer}; waited = how much of the text already waited one round for its end
  window.scanFiles = function (t, data) {
    if (data.length > PIECE_CAP) return;
    let c = t.found;
    if (c && (c.cwd !== t.cwd || c.replay !== !!t.replay)) {
      search(t, c, c.text); // names belong to the folder and the time they were printed in
      stopSearch(t);
      c = null;
    }
    if (!c) c = t.found = { text: "", waited: 0, cwd: t.cwd, replay: !!t.replay, timer: 0 };
    c.text += data;
    if (c.text.length > 2 * TEXT_CAP) {
      c.text = c.text.slice(-TEXT_CAP);
      c.waited = 0;
    }
    if (!c.timer) c.timer = setTimeout(round, SCAN_MS, t);
  };
  function round(t) {
    const c = t.found;
    if (!c) return;
    c.timer = 0;
    // a name that was cut between two pieces: what follows the last space waits one round for its end
    let cut = c.text.length;
    if (cut > c.waited) while (cut && !/\s/.test(c.text[cut - 1])) cut--;
    const rest = c.text.slice(cut);
    const waits = rest && rest.length <= NAME_CAP;
    const text = waits ? c.text.slice(0, cut) : c.text;
    c.text = waits ? rest : "";
    c.waited = c.text.length;
    if (waits) c.timer = setTimeout(round, SCAN_MS, t);
    search(t, c, text);
  }
  function stopSearch(t) {
    if (t.found) clearTimeout(t.found.timer);
    t.found = null;
  }
  const closeTab0 = window.closeTab;
  window.closeTab = function (t) {
    const r = closeTab0.apply(this, arguments);
    if (t && !byId[t.id]) stopSearch(t);
    return r;
  };
  function search(t, c, data) {
    if (!/\.[A-Za-z0-9]{1,5}/.test(data)) return;
    // the patterns need quadratic time on a long run without a break (base64), and no name is that long
    data = data.replace(/[\w.@~\\\/:%+=-]+/g, run => (run.length > NAME_CAP ? " " : run));
    if (!c.replay) scanImages(t, data);
    t.feed = t.feed || [];
    t.fseen = t.fseen || new Set();
    t.fpend = t.fpend || [];
    const txt = clean(data);
    ABS.lastIndex = 0;
    let m,
      n = 0;
    while ((m = ABS.exec(txt)) && n < PER_SCAN) {
      const p = m[0].replace(/[.,;:)\]]+$/, "").replace(/:\d+(?::\d+)?$/, "");
      const could = [p];
      // a full path without quotes may go on after a space; the disk decides which of these are there
      if (/^(?:[A-Za-z]:|~|\/)/.test(p))
        for (const x of longerLinks(txt, { start: m.index, end: m.index + m[0].length, text: m[0] }))
          could.push(x.text.replace(/:\d+(?::\d+)?$/, ""));
      for (const name of could) {
        if (!EXT.test(name)) continue;
        const abs = absPath(name, c.cwd),
          k = abs.toLowerCase();
        if (t.fseen.has(k)) continue;
        t.fseen.add(k);
        capSet(t.fseen, SEEN_CAP);
        n++;
        t.fpend.push({ path: abs, at: c.replay ? 0 : Date.now() });
      }
    }
    if (t.fpend.length && !t.ftimer)
      t.ftimer = setTimeout(() => {
        t.ftimer = 0;
        const L = t.fpend.splice(0, CHECK_BATCH);
        if (L.length) J({ t: "exists", id: t.id, paths: L.map(x => x.path) });
        t.fwait = t.fwait || {};
        for (const x of L) t.fwait[x.path.toLowerCase()] = x;
      }, CHECK_DELAY_MS);
  }

  window.onExists = function (o) {
    const t = byId[o.id];
    if (!t) return;
    const ok = new Set((o.ok || []).map(x => x.toLowerCase())),
      W = t.fwait || {};
    for (const k of (o.paths || []).map(x => x.toLowerCase())) {
      const x = W[k];
      delete W[k];
      if (x && ok.has(k)) {
        x.img = IMG.test(x.path);
        t.feed.push(x);
        if (x.img) J({ t: "thumb", path: x.path });
      }
    }
    t.feed.sort((a, b) => (a.at || 0) - (b.at || 0));
    if (t.feed.length > LIST_CAP) t.feed.splice(0, t.feed.length - LIST_CAP);
    if (V.path === CHATP && active === t) drawFeed();
  };

  const oldThumb = window.onThumb;
  window.onThumb = function (o) {
    if (o && o.ok)
      for (const t of tabs) for (const x of t.feed || []) if (x.path === o.path && !x.data) x.data = o.data;
    if (oldThumb) oldThumb(o);
    if (V.path === CHATP) drawFeed();
  };

  /* ---------- Claude's record ---------- */
  const open = () => V.path === CHATP && $("#view").classList.contains("on");
  function ask() {
    const t = active;
    if (t && !t.machine && !t.sfBusy) {
      t.sfBusy = Date.now();
      J({ t: "sfiles", id: t.id, cwd: t.cwd || "", ttl: t.title || "", have: t.sf ? t.sf.ver : "" });
      setTimeout(() => {
        t.sfBusy = 0;
      }, REPLY_LIMIT_MS);
    }
  }
  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "sfiles") {
      const t = byId[o.id];
      if (!t) return;
      if (!o.ok) {
        if (t.sf) {
          t.sf = null;
          if (active === t) drawFeed();
        }
        return;
      }
      const pic = t.sf ? t.sf.pic : {};
      t.sf = { ver: o.ver, edits: o.edits || [], pics: o.pics || [], pic };
      if (active === t) drawFeed();
      return;
    }
    if (o && o.t === "sfPic") {
      const t = byId[o.id];
      if (!t || !t.sf) return;
      t.sf.pic[o.key] = o.data || "none";
      for (const f of document.querySelectorAll("#vb .fpic")) if (f.dataset.key === o.key) paint(f, o.data || "none");
      return;
    }
    if (o && o.t === "sfOpen") {
      if (o.path) openFile(o.path);
      else toast("This picture is not there any more");
      return;
    }
    return route0.apply(this, arguments);
  };
  function paint(f, d) {
    const h = f.querySelector(".fph");
    h.textContent = "";
    if (d === "none") {
      h.textContent = "not there any more";
      return;
    }
    const i = document.createElement("img");
    i.src = d;
    i.alt = f.title;
    h.append(i);
  }
  // pictures are fetched when they come into view, so a long session costs nothing
  const eye = new IntersectionObserver(
    L => {
      for (const x of L)
        if (x.isIntersecting) {
          eye.unobserve(x.target);
          const t = active,
            k = x.target.dataset.key;
          if (t && t.sf && !t.sf.pic[k]) J({ t: "sfPic", id: t.id, key: k });
        }
    },
    { rootMargin: "300px" },
  );

  /* ---------- drawing ---------- */
  const mk = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x != null) e.textContent = x;
    return e;
  };
  // five squares like on a pull request: green = added, red = removed, empty = the rest
  function squares(a, d) {
    const n = a + d,
      f = x => (n <= 5 ? x : Math.floor((x / n) * 5));
    let g = f(a),
      r = f(d);
    if (a && !g) {
      g = 1;
      if (g + r > 5) r--;
    }
    if (d && !r && g + r < 5 && n <= 5) r = 1;
    return [g, r, 5 - g - r];
  }
  function counts(a, d, tip) {
    const w = mk("span", "fdiff");
    w.title = tip;
    w.setAttribute("aria-label", a + " lines added, " + d + " removed");
    w.append(mk("b", "fa", "+" + a), mk("b", "fd", "-" + d));
    const q = mk("span", "fsq");
    squares(a, d).forEach((n, i) => {
      for (let k = 0; k < n; k++) q.append(mk("i", ["a", "d", ""][i]));
    });
    w.append(q);
    return w;
  }
  // a path as short as it stays clear: from the session's folder, or from the home folder
  const near = (p, t) => {
    const folder = (t.cwd || "").replace(/[\\/]+$/, "");
    if (folder && p.toLowerCase().startsWith(folder.toLowerCase() + Os.native("/").toLowerCase()))
      return p.slice(folder.length + 1);
    return HOME && p.startsWith(HOME) ? "~" + p.slice(HOME.length) : p;
  };
  const when = ms => (ms ? (dayOf(ms) === "Today" ? "" : dayOf(ms) + " ") + clock(ms) : "");
  function press(e, fn) {
    e.tabIndex = 0;
    e.setAttribute("role", "button");
    e.onclick = fn;
    e.onkeydown = k => {
      if ((k.key === "Enter" || k.key === " ") && k.target === e) {
        k.preventDefault();
        fn();
      }
    };
  }
  function line(path, t, at, extra, gone, data) {
    const r = mk("div", "fi" + (data ? " img" : "") + (gone ? " gone" : ""));
    if (data) {
      const i = mk("img");
      i.src = data;
      i.loading = "lazy";
      i.alt = "";
      r.append(i);
    } else
      r.append(
        mk("span", "fic", (leaf(path).includes(".") ? path.split(".").pop() : "file").slice(0, 4).toUpperCase()),
      );
    const tx = mk("div", "ft"),
      sub = mk("small", "", cleanText(dirOf(near(path, t)) || ".", 4096)),
      nm = mk("b", "", cleanText(leaf(path), 256));
    sub.title = path;
    if (gone) nm.append(mk("em", "", "deleted or moved"));
    tx.append(nm, sub);
    r.append(tx);
    if (extra) r.append(extra);
    r.append(mk("time", "", when(at)));
    press(r, () => (gone ? toast("This file is not there any more") : openFile(path)));
    if (!gone)
      r.oncontextmenu = e => {
        e.preventDefault();
        fileMenu(e, path);
      };
    return r;
  }
  let show = "all",
    drawn = "";
  function drawFeed() {
    const b = $("#vb");
    if (!b || V.path !== CHATP) return;
    const t = active,
      sf = t && t.sf,
      E = sf ? sf.edits : [],
      P = sf ? sf.pics : [];
    const known = new Set(E.map(x => x.path.toLowerCase()).concat(P.map(x => x.path.toLowerCase()))),
      M = (t && t.feed ? t.feed.slice().reverse() : []).filter(x => !known.has(x.path.toLowerCase()));
    const sig = JSON.stringify([
      t && t.id,
      t && tabTitle(t),
      t && t.cwd,
      show,
      sf && sf.ver,
      M.map(x => x.path + (x.data ? 1 : 0)),
      new Date().toDateString(),
    ]);
    if (sig === drawn && b.querySelector(".feed,.fnone")) return;
    drawn = sig;
    eye.disconnect(); // the pictures drawn before are gone
    const top = b.scrollTop;
    b.textContent = "";
    $("#vt").textContent = "Files in this session";
    $("#vt").appendChild(mk("small", "", t ? tabTitle(t) : ""));
    if (!E.length && !P.length && !M.length) {
      b.append(
        mk(
          "div",
          "vn fnone",
          t && t.kind === "claude"
            ? "Nothing yet. Files Claude edits, pictures you send it and pictures it takes appear here."
            : "No files yet. Files this session mentions appear here.",
        ),
      );
      return;
    }
    const w = mk("div", "feed"),
      bar = mk("div", "fbar");
    bar.setAttribute("role", "radiogroup");
    bar.setAttribute("aria-label", "Show");
    const kinds = [
      ["all", "All", E.length + P.length + M.length],
      ["edit", "Edited", E.length],
      ["pic", "Pictures", P.length],
      ["say", "Mentioned", M.length],
    ];
    if (!kinds.some(k => k[0] === show && k[2])) show = "all";
    for (const [k, n, c] of kinds) {
      const x = mk("button", show === k ? "on" : "", n);
      x.type = "button";
      x.append(mk("span", "", c));
      x.disabled = !c;
      x.setAttribute("role", "radio");
      x.setAttribute("aria-checked", show === k);
      x.onclick = () => {
        show = k;
        b.scrollTop = 0;
        drawFeed();
        const f = b.querySelector(".fbar .on");
        if (f) f.focus();
      };
      bar.append(x);
    }
    w.append(bar);
    const want = k => show === "all" || show === k,
      head = (x, extra) => {
        const h = mk("h4", "", x);
        if (extra) h.append(extra);
        w.append(h);
      };
    if (E.length && want("edit")) {
      const A = E.reduce((s, x) => s + x.add, 0),
        D = E.reduce((s, x) => s + x.del, 0);
      head(
        E.length + (E.length === 1 ? " file edited" : " files edited"),
        counts(A, D, "All edits of this conversation"),
      );
      for (const x of E)
        w.append(
          line(
            x.path,
            t,
            x.at,
            counts(
              x.add,
              x.del,
              (x.made ? "New file. " : "") +
                x.times +
                (x.times === 1 ? " edit" : " edits") +
                " by Claude in this conversation: " +
                x.add +
                " lines added, " +
                x.del +
                " removed",
            ),
            x.gone,
          ),
        );
    }
    if (P.length && want("pic"))
      for (const [k, n] of [
        ["sent", "Pictures you sent"],
        ["claude", "Pictures Claude took or opened"],
      ]) {
        const L = P.filter(x => x.kind === k);
        if (!L.length) continue;
        head(n);
        const g = mk("div", "fgrid");
        for (const x of L) {
          const f = mk("div", "fpic"),
            name = x.path ? leaf(x.path) : k === "sent" ? "Picture" : "Screenshot";
          f.dataset.key = x.key;
          f.title = x.path || name;
          f.append(
            mk("div", "fph"),
            mk("b", "", cleanText(/^image-[0-9a-f]{20,}\./.test(name) ? "Picture" : name, 120)),
            mk("time", "", when(x.at)),
          );
          press(f, () => J({ t: "sfOpen", id: t.id, key: x.key }));
          if (x.path)
            f.oncontextmenu = e => {
              e.preventDefault();
              fileMenu(e, x.path);
            };
          g.append(f);
          if (sf.pic[x.key]) paint(f, sf.pic[x.key]);
          else eye.observe(f);
        }
        w.append(g);
      }
    if (M.length && want("say")) {
      head("Mentioned in this session");
      for (const x of M) w.append(line(x.path, t, x.at, null, false, x.img && x.data));
    }
    b.append(w);
    b.scrollTop = top;
  }
  window.startChat = function () {
    drawn = "";
    ask();
    drawFeed();
  };
  window.drawFeed = drawFeed;
  setInterval(() => {
    if (open() && !document.hidden && !scrolling()) {
      ask();
      drawFeed();
    }
  }, REFRESH_MS);
  window.FeedParts = { squares };
})();
