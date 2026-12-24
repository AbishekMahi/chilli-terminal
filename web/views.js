// What the viewer shows beyond text and markdown, loaded on first use: CSV/TSV table, JSON tree, PDF, audio, video, zip entry
// list, hex preview and info cards for other files, a warning card for programs and scripts.
(function (root) {
  "use strict";
  const TABLE_ROWS = 2000;
  const TABLE_COLS = 60;
  const JSON_CHARS = 2 * 1048576;
  const JSON_CHILDREN = 1000;
  // RFC 4180-ish: quotes, doubled quotes, separators and newlines inside quotes; stops after maxRows rows
  function parseCsv(text, sep, maxRows) {
    sep = sep || ",";
    maxRows = maxRows || TABLE_ROWS;
    const rows = [];
    let row = [],
      f = "",
      q = false,
      i = 0;
    const n = text.length;
    if (text.charCodeAt(0) === 0xfeff) i = 1;
    for (; i < n; i++) {
      const c = text[i];
      if (q) {
        if (c === '"') {
          if (text[i + 1] === '"') {
            f += '"';
            i++;
          } else q = false;
        } else f += c;
        continue;
      }
      if (c === '"' && f === "") q = true;
      else if (c === sep) {
        row.push(f);
        f = "";
      } else if (c === "\n" || c === "\r") {
        if (c === "\r" && text[i + 1] === "\n") i++;
        row.push(f);
        f = "";
        rows.push(row);
        row = [];
        if (rows.length >= maxRows) return { rows, more: i < n - 1 };
      } else f += c;
    }
    if (f !== "" || row.length) {
      row.push(f);
      rows.push(row);
    }
    return { rows, more: false };
  }
  // classic 16-bytes-per-line dump: offset, hex, printable ASCII
  function hexDump(bytes) {
    const L = [];
    for (let o = 0; o < bytes.length; o += 16) {
      const s = bytes.slice(o, o + 16);
      let h = "",
        a = "";
      for (let k = 0; k < 16; k++) {
        h += k < s.length ? s[k].toString(16).padStart(2, "0") + " " : "   ";
        if (k === 7) h += " ";
        if (k < s.length) a += s[k] >= 32 && s[k] < 127 ? String.fromCharCode(s[k]) : ".";
      }
      L.push(o.toString(16).padStart(8, "0") + "  " + h + " " + a);
    }
    return L.join("\n");
  }
  // virtual list: which rows to put in the DOM for a viewport (fixed row height, `over` extra rows above and below)
  function listWindow(count, rowH, scrollTop, viewH, over) {
    if (!count) return { start: 0, end: 0 };
    const first = Math.floor(scrollTop / rowH),
      vis = Math.ceil(viewH / rowH);
    const start = Math.max(0, Math.min(count, first - over)),
      end = Math.max(start, Math.min(count, first + vis + over));
    return { start, end };
  }
  const api = { parseCsv, hexDump, listWindow };
  if (typeof module !== "undefined" && module.exports) {
    module.exports = api;
    return;
  }

  const mk = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt != null) e.textContent = txt;
    return e;
  };
  const css = `
.vk-table{border-collapse:collapse;font:12px "JetBrains Mono",monospace;white-space:nowrap}
.vk-wrap{overflow:auto;max-height:100%;contain:content}
.vk-table th{position:sticky;top:0;background:var(--panel);color:var(--accent);text-align:left;z-index:1;box-shadow:inset 0 -1px var(--line2)}
.vk-table th,.vk-table td{padding:3px 10px;border-right:1px solid var(--line);max-width:420px;overflow:hidden;text-overflow:ellipsis}
.vk-table tr:nth-child(even) td{background:color-mix(in srgb,var(--fg) 3%,transparent)}
.vk-table td.n{color:var(--muted);text-align:right;user-select:none}
.vk-bar{display:flex;gap:8px;align-items:center;margin:0 0 10px;font:12px "Inter",sans-serif;color:var(--muted);flex-wrap:wrap}
.vk-json{font:12.5px/1.6 "JetBrains Mono",monospace}.vk-json details{padding-left:16px}.vk-json summary{cursor:pointer;margin-left:-16px;list-style:none}
.vk-json summary::before{content:"\\25B8 ";color:var(--muted)}.vk-json details[open]>summary::before{content:"\\25BE "}
.vk-json .k{color:#9cdcfe}.vk-json .s{color:#ce9178}.vk-json .num{color:#b5cea8}.vk-json .b{color:#569cd6}.vk-json .m{color:var(--muted)}
.vk-card{max-width:560px;margin:10px auto;padding:18px 20px;border:1px solid var(--line2);border-radius:10px;background:var(--bg);font:13px/1.6 "Inter",sans-serif}
.vk-card h3{margin:0 0 6px;font-size:15px;word-break:break-all}.vk-card .meta{color:var(--muted);font-size:12px}.vk-card .row2{display:flex;gap:8px;flex-wrap:wrap;margin-top:12px}
.vk-card.risk{border-color:var(--work)}.vk-card.risk h3::before{content:"\\26A0 ";color:var(--work)}
.vk-hex{font:12px/1.5 "JetBrains Mono",monospace;white-space:pre;color:var(--muted);margin-top:14px}
.vk-media{width:100%;height:calc(100% - 4px);border:0;background:#fff;border-radius:6px;display:block}
.vk-av{width:100%;max-height:calc(100% - 40px);display:block;background:#000;border-radius:8px}
#vb.full{padding:0;overflow:hidden}`;
  const st = document.createElement("style");
  st.textContent = css;
  document.head.appendChild(st);
  const KB = n =>
    n >= 1048576 ? (n / 1048576).toFixed(1) + " MB" : n >= 1024 ? Math.round(n / 1024) + " KB" : n + " B";
  const b64 = s => {
    const r = atob(s || ""),
      u = new Uint8Array(r.length);
    for (let i = 0; i < r.length; i++) u[i] = r.charCodeAt(i);
    return u;
  };
  const btn = (t, fn, cls) => {
    const b = mk("button", "pill" + (cls ? " " + cls : ""), t);
    b.onclick = fn;
    return b;
  };

  function card(box, o, title, text, risky) {
    const c = mk("div", "vk-card" + (risky ? " risk" : ""));
    c.append(
      mk("h3", "", title),
      mk("div", "meta", leaf(o.path) + " \u00b7 " + KB(o.size || 0) + (o.why ? " \u00b7 " + o.why : "")),
    );
    if (text) c.append(mk("p", "", text));
    const r = mk("div", "row2");
    if (!risky) r.append(btn("Open with default app", () => J({ t: "openWith", mode: "default", path: o.path }), "go"));
    r.append(
      btn(osT("Show in Windows Explorer"), () => J({ t: "openWith", mode: "reveal", path: o.path })),
      btn("Copy path", () => J({ t: "copy", text: o.path })),
    );
    c.appendChild(r);
    box.appendChild(c);
    return c;
  }
  function hex(box, o) {
    if (!o.hex) return;
    const h = mk("div", "vk-hex");
    h.textContent = "First " + KB(atob(o.hex).length) + " as hex:\n\n" + hexDump(b64(o.hex));
    box.appendChild(h);
  }

  function table(box, o, sep) {
    const { rows, more } = parseCsv(o.text, sep, TABLE_ROWS);
    const bar = mk("div", "vk-bar");
    const cols = rows.reduce((m, r) => Math.max(m, r.length), 0),
      shown = Math.min(cols, TABLE_COLS);
    bar.append(
      mk(
        "span",
        "",
        rows.length +
          " rows" +
          (more ? " (first " + TABLE_ROWS + " shown)" : "") +
          " \u00b7 " +
          cols +
          " columns" +
          (cols > shown ? " (first " + shown + " shown)" : ""),
      ),
      btn("Show as text", () => window.showRaw && showRaw(o)),
    );
    box.appendChild(bar);
    if (!rows.length) return;
    const w = mk("div", "vk-wrap"),
      t = mk("table", "vk-table"),
      th = mk("thead"),
      hr = mk("tr");
    hr.appendChild(mk("th", "", "#"));
    for (let c = 0; c < shown; c++) hr.appendChild(mk("th", "", rows[0][c] == null ? "" : rows[0][c].slice(0, 200)));
    th.appendChild(hr);
    t.appendChild(th);
    const tb = mk("tbody"),
      frag = document.createDocumentFragment();
    for (let r = 1; r < rows.length; r++) {
      const tr = mk("tr");
      tr.appendChild(mk("td", "n", String(r)));
      for (let c = 0; c < shown; c++) {
        const v = rows[r][c] == null ? "" : rows[r][c];
        const td = mk("td", "", v.length > 300 ? v.slice(0, 300) + "\u2026" : v);
        if (v.length > 40) td.title = v.slice(0, 2000);
        tr.appendChild(td);
      }
      frag.appendChild(tr);
    }
    tb.appendChild(frag);
    t.appendChild(tb);
    w.appendChild(t);
    box.appendChild(w);
    // the table scrolls inside #vb: give it the remaining height so the header can stick
    w.style.maxHeight = "calc(100% - " + (bar.offsetHeight + 12) + "px)";
    box.style.overflow = "hidden";
  }

  function jsonView(box, o) {
    let v;
    try {
      v = JSON.parse(o.text.replace(/^\uFEFF/, ""));
    } catch (e) {
      return false;
    }
    const bar = mk("div", "vk-bar");
    bar.append(
      mk("span", "", "JSON \u00b7 " + KB(o.size || o.text.length)),
      btn("Expand all", () =>
        root.querySelectorAll("details").forEach(d => {
          if (!d.open) {
            d.open = true;
            d.dispatchEvent(new Event("toggle"));
          }
        }),
      ),
      btn("Collapse all", () => root.querySelectorAll("details").forEach(d => (d.open = false))),
      btn("Show as text", () => window.showRaw && showRaw(o)),
    );
    box.appendChild(bar);
    const root = mk("div", "vk-json");
    box.appendChild(root);
    const leafEl = x => {
      if (x === null) return mk("span", "b", "null");
      const t = typeof x;
      if (t === "string") return mk("span", "s", JSON.stringify(x.length > 2000 ? x.slice(0, 2000) + "\u2026" : x));
      if (t === "number") return mk("span", "num", String(x));
      return mk("span", "b", String(x));
    };
    // children are built when a node is opened, so a 2 MB file does not create 100 000 elements up front
    function node(key, x, depth, into) {
      const isObj = x && typeof x === "object";
      const label = mk("span");
      if (key !== null) {
        label.append(mk("span", "k", JSON.stringify(key)), mk("span", "m", ": "));
      }
      if (!isObj) {
        const d = mk("div");
        d.append(label, leafEl(x));
        into.appendChild(d);
        return;
      }
      const arr = Array.isArray(x),
        keys = arr ? null : Object.keys(x),
        n = arr ? x.length : keys.length,
        det = mk("details"),
        sum = mk("summary");
      sum.append(label, mk("span", "m", arr ? "[" + n + "]" : "{" + n + "}"));
      det.appendChild(sum);
      let built = false;
      const build = () => {
        if (built || !det.open) return;
        built = true;
        const f = document.createDocumentFragment();
        for (let i = 0; i < Math.min(n, JSON_CHILDREN); i++)
          node(arr ? null : keys[i], arr ? x[i] : x[keys[i]], depth + 1, f);
        if (n > JSON_CHILDREN) f.appendChild(mk("div", "m", "\u2026 " + (n - JSON_CHILDREN) + " more"));
        det.appendChild(f);
      };
      det.addEventListener("toggle", build);
      if (depth < 1) {
        det.open = true;
        build();
      }
      into.appendChild(det);
    }
    node(null, v, 0, root);
    return true;
  }

  function media(box, o) {
    if (!o.url) {
      card(box, o, "Cannot show this file here", o.why || "");
      return;
    }
    box.classList.add("full");
    if (o.kind === "pdf") {
      const f = mk("iframe", "vk-media");
      f.title = leaf(o.path);
      f.src = o.url;
      f.setAttribute("referrerpolicy", "no-referrer");
      box.appendChild(f);
      return;
    }
    const el = mk(o.kind === "audio" ? "audio" : "video", "vk-av");
    el.controls = true;
    el.preload = "metadata";
    el.src = o.url;
    box.classList.remove("full");
    box.appendChild(el);
    el.onerror = () => {
      el.remove();
      card(box, o, "This " + o.kind + " format cannot be played here", "Try the default app.");
    };
  }

  function zipView(box, o) {
    const bar = mk("div", "vk-bar");
    bar.append(
      mk(
        "span",
        "",
        "Archive \u00b7 " +
          (o.total || 0) +
          " entries" +
          (o.total > 500 ? " (first 500 listed)" : "") +
          " \u00b7 " +
          KB(o.size) +
          " \u00b7 nothing is extracted",
      ),
      btn("Open with default app", () => J({ t: "openWith", mode: "default", path: o.path })),
      btn(osT("Show in Windows Explorer"), () => J({ t: "openWith", mode: "reveal", path: o.path })),
    );
    box.appendChild(bar);
    const w = mk("div", "vk-wrap"),
      t = mk("table", "vk-table"),
      hr = mk("tr");
    for (const h of ["Name", "Size", "Packed", "Modified"]) hr.appendChild(mk("th", "", h));
    const th = mk("thead");
    th.appendChild(hr);
    t.appendChild(th);
    const tb = mk("tbody");
    for (const e of o.entries || []) {
      const tr = mk("tr");
      tr.append(mk("td", "", e.n), mk("td", "n", KB(e.size)), mk("td", "n", KB(e.packed)), mk("td", "", e.at));
      tb.appendChild(tr);
    }
    t.appendChild(tb);
    w.appendChild(t);
    box.appendChild(w);
  }

  // returns true when it drew the file
  function show(box, o) {
    box.classList.remove("full");
    const ext = (leaf(o.path).split(".").pop() || "").toLowerCase();
    if (o.risky && o.kind !== "text") {
      card(
        box,
        o,
        "Program or script: not opened",
        osT("Chilli never runs programs or scripts from the viewer. Reveal it in Explorer if you mean to use it."),
        true,
      );
      hex(box, o);
      return true;
    }
    if (o.kind === "pdf" || o.kind === "audio" || o.kind === "video") {
      media(box, o);
      return true;
    }
    if (o.kind === "zip") {
      zipView(box, o);
      return true;
    }
    if (o.kind === "office") {
      card(box, o, "Office document", "Chilli does not render Office files. Open it with its app.");
      hex(box, o);
      return true;
    }
    if (o.kind === "archive") {
      card(box, o, "Archive", "Only .zip archives are listed here; nothing is ever extracted.");
      hex(box, o);
      return true;
    }
    if (o.kind === "bin") {
      card(box, o, "Binary file", o.why || "");
      hex(box, o);
      return true;
    }
    if (o.kind === "text" && !o.part && !o.raw) {
      if (ext === "csv") {
        table(box, o, ",");
        return true;
      }
      if (ext === "tsv" || ext === "tab") {
        table(box, o, "\t");
        return true;
      }
      if (ext === "json" && o.text.length <= JSON_CHARS && jsonView(box, o)) return true;
    }
    return false;
  }
  root.ChilliViews = { show, parseCsv, hexDump };
})(typeof window !== "undefined" ? window : globalThis);
