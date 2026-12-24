// The built-in editor, loaded on the first "Edit": a textarea with line numbers and a layer of colours behind it for files of a
// known language that are not too large. Buffers live here by path, so changing the session or the file keeps the edits.
// The program saves ("write") with the same encoding and line endings, and refuses when the file changed on disk.
(function () {
  "use strict";
  const L = window.EditModelLib;
  const mk = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt != null) e.textContent = txt;
    return e;
  };
  const HL_MAX = 150000; // characters; colouring a larger file on every edit is too slow
  const HL_DELAY_MS = 260;
  const FIND_CAP = 10000;
  const css = `
#vb.editing{padding:0;overflow:hidden;display:flex;flex-direction:column}
.ed{display:flex;flex-direction:column;flex:1;min-height:0}
.edbar{display:flex;align-items:center;gap:6px;flex-wrap:wrap;padding:6px 10px;border-bottom:1px solid var(--line);font:12px "Inter",sans-serif;color:var(--muted)}
.edbar .pill{padding:3px 10px;font-size:12px}.edbar .sp{flex:1;min-width:0}.edbar .edst{font:11.5px "JetBrains Mono",monospace;white-space:nowrap;flex:none}
.edbar .warn{color:var(--work);flex-basis:100%}
.edfind{display:none;align-items:center;gap:6px;padding:5px 10px;border-bottom:1px solid var(--line);font:12px "Inter",sans-serif}
.edfind.on{display:flex}.edfind input{flex:1;min-width:60px;background:var(--bg);color:var(--fg);border:1px solid var(--line2);border-radius:5px;padding:4px 7px;font:12.5px "JetBrains Mono",monospace;outline:none}
.edfind input:focus{border-color:var(--accent)}.edfind button{background:none;border:1px solid var(--line2);color:var(--fg);border-radius:5px;padding:2px 8px;cursor:pointer;font:12px "JetBrains Mono",monospace}
.edfind button.on{border-color:var(--accent);color:var(--accent)}.edfind .cnt{color:var(--muted);font:11.5px "JetBrains Mono",monospace;min-width:54px;text-align:right}
.edwrap{flex:1;min-height:0;display:flex;position:relative;overflow:hidden;contain:strict}
.edgut{flex:none;overflow:hidden;padding:10px 10px 40px 8px;text-align:right;color:#6e7681;border-right:1px solid var(--line);user-select:none;font:12.5px/1.55 "JetBrains Mono",monospace;white-space:pre;min-width:3ch}
.edgut>div,.edhl>code{display:block;will-change:transform}
.edstage{position:relative;flex:1;min-width:0;overflow:hidden}
.edhl,.edta{position:absolute;inset:0;margin:0;padding:10px 14px 40px;font:12.5px/1.55 "JetBrains Mono",monospace;white-space:pre;tab-size:4;border:0;letter-spacing:0;font-variant-ligatures:none}
.edhl{pointer-events:none;color:#d4d4d4;overflow:hidden}
.edta{background:transparent;color:var(--fg);caret-color:var(--accent);resize:none;outline:none;overflow:auto;overscroll-behavior:contain}
.ed.hl:not(.stale) .edta{color:transparent}.ed.hl:not(.stale) .edta::selection{color:transparent;background:color-mix(in srgb,var(--accent) 35%,transparent)}
.ed.stale .edhl{visibility:hidden}
body.light .edhl{color:#1f2328}body.light .edgut{color:#8c959f}
.vtab.dirty span::after{content:" ●";color:var(--accent)}`;
  const st = document.createElement("style");
  st.textContent = css;
  document.head.appendChild(st);

  const bufs = new Map(); // path -> {model, enc, eol, hash, lang, path, scroll, sel, sending}
  let rid = 1;
  const waiting = new Map();
  const dirtyCount = () => {
    let n = 0;
    for (const b of bufs.values()) if (b.model.dirty) n++;
    return n;
  };
  let lastN = -1;
  function report() {
    const n = dirtyCount();
    if (n !== lastN) {
      lastN = n;
      J({ t: "dirty", n });
    }
    if (typeof drawVTabs === "function") drawVTabs();
  }

  function save(path, force) {
    const b = bufs.get(path);
    if (!b) return Promise.resolve(false);
    const text = b.model.text,
      id = rid++;
    b.sending = text;
    J({ t: "write", rid: id, path, text, enc: b.enc, eol: L.eolFor(text, b.eol), hash: b.hash || "", force: !!force });
    return new Promise(res => waiting.set(id, { path, text, res }));
  }
  function onSaved(o) {
    const w = waiting.get(o.rid);
    if (!w) return;
    waiting.delete(o.rid);
    const b = bufs.get(w.path);
    if (o.ok) {
      if (b) {
        b.hash = o.hash;
        b.model.saved = w.text;
        if (b.eol === "mixed" || b.eol === "none") b.eol = L.eolFor(w.text, b.eol);
      }
      toast("Saved " + leaf(w.path));
      report();
      cur && cur.path === w.path && cur.status();
      w.res(true);
      return;
    }
    if (cur && cur.path === w.path) cur.problem(o.error);
    else
      toast(
        o.error === "CHANGED"
          ? leaf(w.path) + " changed on disk: not saved"
          : o.error === "DELETED"
            ? leaf(w.path) + " was deleted or moved: not saved"
            : "Not saved: " + o.error,
      );
    w.res(false);
  }

  let cur = null; // the editor on screen
  function mount(box, o) {
    let b = bufs.get(o.path);
    if (!b || !b.model.dirty) {
      b = {
        model: new L.EditModel(o.text),
        enc: o.enc || "utf8",
        eol: o.eol || "lf",
        hash: o.hash,
        path: o.path,
        scroll: b ? b.scroll : 0,
        sel: b ? b.sel : [0, 0],
      };
      bufs.set(o.path, b);
    } else if (o.hash && o.hash !== b.hash) b.diskChanged = true;
    box.textContent = "";
    box.classList.add("editing");
    const lang = langOf(o.path),
      useHl = !!(lang && window.hljs && hljs.getLanguage(lang));
    const ed = mk("div", "ed" + (useHl ? " hl" : "")),
      bar = mk("div", "edbar"),
      fb = mk("div", "edfind"),
      wrap = mk("div", "edwrap"),
      gut = mk("div", "edgut"),
      gi = mk("div"),
      stage = mk("div", "edstage"),
      pre = mk("pre", "edhl"),
      code = mk("code"),
      ta = mk("textarea", "edta");
    ta.spellcheck = false;
    ta.wrap = "off";
    ta.setAttribute("autocomplete", "off");
    ta.setAttribute("autocapitalize", "off");
    ta.setAttribute("aria-label", "Edit " + leaf(o.path));
    gut.appendChild(gi);
    pre.appendChild(code);
    stage.append(pre, ta);
    wrap.append(gut, stage);
    const bt = (txt, tip, fn, cls) => {
      const x = mk("button", "pill" + (cls ? " " + cls : ""), txt);
      x.title = tip;
      x.onclick = fn;
      return x;
    };
    const stt = mk("span", "edst"),
      sp = mk("span", "sp"),
      warn = mk("span", "warn");
    warn.hidden = true;
    bar.append(
      bt("Save", osT("Save (Ctrl+S)"), () => doSave(false), "go"),
      bt("Undo", osT("Undo (Ctrl+Z)"), () => undo()),
      bt("Redo", osT("Redo (Ctrl+Y)"), () => redo()),
      bt("Find", osT("Find (Ctrl+F)"), () => openFind("find")),
      bt("Go to line", osT("Go to line (Ctrl+L)"), () => openFind("line")),
      sp,
      stt,
      bt("Done", "Back to the read-only view", () => window.stopEditing && stopEditing(o.path)),
      warn,
    );
    // find / go-to-line bar
    const fq = mk("input"),
      caseB = mk("button", "", "Aa"),
      prevB = mk("button", "", "↑"),
      nextB = mk("button", "", "↓"),
      cnt = mk("span", "cnt"),
      fx = mk("button", "", "✕");
    caseB.title = "Match case";
    prevB.title = "Previous (Shift+Enter)";
    nextB.title = "Next (Enter)";
    fx.title = "Close (Esc)";
    fq.spellcheck = false;
    fb.append(fq, caseB, prevB, nextB, cnt, fx);
    ed.append(bar, fb, wrap);
    box.appendChild(ed);
    ta.value = b.model.text;
    const lh = () => parseFloat(getComputedStyle(ta).lineHeight) || 19.4;
    let lines = -1;
    function gutter() {
      let n = 1,
        t = b.model.text,
        i = -1;
      while ((i = t.indexOf("\n", i + 1)) >= 0) n++;
      if (n === lines) return;
      lines = n;
      gi.textContent = Array.from({ length: n }, (_, k) => k + 1).join("\n"); // one text node, however many lines
    }
    let hlT = 0;
    function highlight(now) {
      if (!useHl) return;
      clearTimeout(hlT);
      if (b.model.text.length > HL_MAX) {
        ed.classList.remove("hl");
        return;
      }
      ed.classList.add("stale");
      hlT = setTimeout(
        () => {
          try {
            // highlight.js escapes the text itself
            code.innerHTML = hljs.highlight(b.model.text + "\n", { language: lang, ignoreIllegals: true }).value;
            ed.classList.remove("stale");
            sync();
          } catch (e) {} // no colours then, the text itself is there
        },
        now ? 0 : HL_DELAY_MS,
      );
    }
    let raf = 0;
    function sync() {
      raf = 0;
      const y = ta.scrollTop,
        x = ta.scrollLeft;
      gi.style.transform = "translateY(" + -y + "px)";
      code.style.transform = "translate(" + -x + "px," + -y + "px)";
    }
    ta.addEventListener(
      "scroll",
      () => {
        if (!raf) raf = requestAnimationFrame(sync);
      },
      { passive: true },
    );
    let stT = 0;
    function status() {
      cancelAnimationFrame(stT);
      stT = requestAnimationFrame(() => {
        const p = ta.selectionStart,
          t = b.model.text,
          ln = L.lineOf(t, p),
          col = p - L.lineStart(t, ln) + 1;
        const encN =
            { utf8: "UTF-8", utf8bom: "UTF-8 BOM", utf16le: "UTF-16 LE", utf16be: "UTF-16 BE" }[b.enc] || b.enc,
          eolN = { crlf: "CRLF", lf: "LF", cr: "CR", mixed: "Mixed", none: "LF" }[b.eol] || "";
        stt.textContent = (b.model.dirty ? "● " : "") + "Ln " + ln + ", Col " + col + " · " + encN + " · " + eolN;
      });
    }
    const selNow = () => [ta.selectionStart, ta.selectionEnd];
    const remember = () => {
      b.model.selBefore = selNow();
    };
    ta.addEventListener("keydown", remember, true);
    ta.addEventListener("mousedown", remember, true);
    ta.addEventListener("beforeinput", e => {
      if (e.inputType === "historyUndo") {
        e.preventDefault();
        undo();
      } else if (e.inputType === "historyRedo") {
        e.preventDefault();
        redo();
      } else remember();
    });
    function changed() {
      const was = b.model.dirty;
      if (b.model.change(ta.value, selNow())) {
        matches = null;
        gutter();
        highlight();
        if (was !== b.model.dirty) report();
        status();
      }
    }
    ta.addEventListener("input", changed);
    function put(r) {
      if (!r) return;
      ta.value = r.text;
      ta.setSelectionRange(r.sel[0], r.sel[1]);
      matches = null;
      gutter();
      highlight(true);
      report();
      status();
      ensureVisible(r.sel[0]);
    }
    const undo = () => {
        put(b.model.undo());
        ta.focus();
      },
      redo = () => {
        put(b.model.redo());
        ta.focus();
      };
    function ensureVisible(pos) {
      const ln = L.lineOf(b.model.text, pos),
        h = lh(),
        top = (ln - 1) * h,
        vh = ta.clientHeight;
      if (top < ta.scrollTop + h || top > ta.scrollTop + vh - 3 * h) ta.scrollTop = Math.max(0, top - vh / 3);
    }
    // find
    let matches = null,
      mi = -1,
      caseOn = false,
      mode = "find";
    function openFind(m) {
      mode = m;
      fb.classList.add("on");
      fq.placeholder = m === "line" ? "Go to line (1 - " + lines + ")" : "Find";
      [caseB, prevB, nextB].forEach(x => (x.hidden = m === "line"));
      if (m === "find") {
        const s = ta.value.slice(ta.selectionStart, ta.selectionEnd);
        if (s && !s.includes("\n")) fq.value = s;
      } else fq.value = "";
      cnt.textContent = "";
      fq.focus();
      fq.select();
      if (m === "find" && fq.value) go(0);
    }
    function closeFind() {
      fb.classList.remove("on");
      ta.focus();
    }
    function go(d) {
      const q = fq.value;
      if (!q) {
        cnt.textContent = "";
        return;
      }
      if (!matches) matches = L.findAll(b.model.text, q, caseOn, FIND_CAP);
      if (!matches.length) {
        cnt.textContent = "0 / 0";
        return;
      }
      const at = ta.selectionStart;
      if (d === 0) mi = matches.findIndex(x => x >= at);
      else if (mi < 0) mi = d > 0 ? matches.findIndex(x => x > at) : matches.length - 1;
      else mi = (mi + d + matches.length) % matches.length;
      if (mi < 0) mi = 0;
      const p = matches[mi];
      ta.focus({ preventScroll: true });
      ta.setSelectionRange(p, p + q.length);
      ensureVisible(p);
      fq.focus({ preventScroll: true });
      cnt.textContent = mi + 1 + " / " + matches.length + (matches.length >= FIND_CAP ? "+" : "");
      status();
    }
    fq.addEventListener("input", () => {
      if (mode === "find") {
        matches = null;
        mi = -1;
        go(0);
      }
    });
    fq.addEventListener("keydown", e => {
      e.stopPropagation();
      if (e.key === "Escape") {
        e.preventDefault();
        closeFind();
      } else if (e.key === "Enter") {
        e.preventDefault();
        if (mode === "line") {
          const n = Math.max(1, Math.min(lines, parseInt(fq.value, 10) || 1)),
            p = L.lineStart(b.model.text, n);
          closeFind();
          ta.setSelectionRange(p, p);
          ensureVisible(p);
          status();
        } else go(e.shiftKey ? -1 : 1);
      } else if (Os.mod(e) && e.key.toLowerCase() === "f") {
        e.preventDefault();
        openFind("find");
      } else if (Os.mod(e) && e.key.toLowerCase() === "l") {
        e.preventDefault();
        openFind("line");
      }
    });
    caseB.onclick = () => {
      caseOn = !caseOn;
      caseB.classList.toggle("on", caseOn);
      matches = null;
      mi = -1;
      go(0);
    };
    nextB.onclick = () => go(1);
    prevB.onclick = () => go(-1);
    fx.onclick = closeFind;
    // the editor owns these keys, so the terminal's Find and the palette shortcuts never fire while you type here
    ta.addEventListener("keydown", e => {
      const k = e.key.toLowerCase(),
        c = Os.mod(e) && !e.altKey;
      let own = true;
      if (c && k === "s") doSave(false);
      else if (c && !e.shiftKey && k === "z") undo();
      else if (c && (k === "y" || (e.shiftKey && k === "z"))) redo();
      else if (c && k === "f") openFind("find");
      else if (c && k === "l") openFind("line");
      else if (k === "f3") go(e.shiftKey ? -1 : 1);
      else if (k === "tab" && !c && !e.shiftKey) {
        remember();
        ta.setRangeText("\t", ta.selectionStart, ta.selectionEnd, "end");
        changed();
      } else if (k === "escape" && fb.classList.contains("on")) closeFind();
      else own = false;
      if (own) {
        e.preventDefault();
        e.stopPropagation();
      } else if (c && ["v", "c", "x", "a", "g", "b"].includes(k)) e.stopPropagation(); // they act on the text here, not on the terminal
    });
    ta.addEventListener("keyup", status);
    ta.addEventListener("click", status);
    function doSave(force) {
      warn.hidden = true;
      return save(o.path, force);
    }
    function problem(err) {
      warn.hidden = false;
      warn.textContent = "";
      const msg =
        err === "CHANGED"
          ? "Not saved: the file changed on disk since you opened it."
          : err === "DELETED"
            ? "Not saved: the file was deleted or moved since you opened it."
            : "Not saved: " + err;
      warn.append(mk("span", "", msg + " "));
      if (err === "CHANGED" || err === "DELETED") {
        const keep = bt(
            err === "CHANGED" ? "Overwrite with my version" : "Save it again here",
            "Write your version anyway",
            () => doSave(true),
          ),
          rl = bt("Reload from disk", "Throw away your edits and load the file as it is now", () => {
            bufs.delete(o.path);
            report();
            window.selectFile && selectFile(o.path);
          });
        warn.append(keep, " ", rl);
      }
    }
    // restore position
    gutter();
    highlight(true);
    requestAnimationFrame(() => {
      ta.scrollTop = b.scroll || 0;
      ta.scrollLeft = 0;
      try {
        ta.setSelectionRange(b.sel[0], b.sel[1]);
      } catch (e) {}
      sync();
      status();
      if (o.line) {
        const p = L.lineStart(b.model.text, o.line);
        ta.setSelectionRange(p, p);
        ensureVisible(p);
      }
      ta.focus({ preventScroll: true });
    });
    if (b.diskChanged) problem("CHANGED");
    else if (b.eol === "mixed") {
      warn.hidden = false;
      warn.textContent =
        "This file mixes line endings; saving writes " +
        L.eolFor(b.model.text, "mixed").toUpperCase() +
        " on every line.";
    }
    cur = {
      path: o.path,
      status,
      problem,
      unmount() {
        b.scroll = ta.scrollTop;
        b.sel = selNow();
        clearTimeout(hlT);
        if (!b.model.dirty) b.model = new L.EditModel(""); // opened again it is read from the disk; only the position stays
        box.classList.remove("editing");
        cur = null;
      },
    };
    return cur;
  }

  window.Edit = {
    bufs,
    mount,
    save,
    onSaved,
    dirtyCount,
    isDirty: p => {
      const b = bufs.get(p);
      return !!(b && b.model.dirty);
    },
    dirtyPaths: () => [...bufs.values()].filter(b => b.model.dirty).map(b => b.path),
    drop(p) {
      bufs.delete(p);
      report();
    },
    unmount() {
      if (cur) cur.unmount();
    },
    current: () => cur && cur.path,
  };
})();
