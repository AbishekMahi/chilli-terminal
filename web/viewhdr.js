// Which header buttons the viewer shows for each kind of content, and which tabs a close closes. Pure rules, no DOM, tested by
// tests/test-viewer-header.js. applyHeader in viewer.js reads this. The table and its reasons: docs/VIEWER-HEADER-MATRIX.txt
(function (root) {
  "use strict";
  const osT = typeof module !== "undefined" && module.exports ? require("./os.js").text : root.osT;
  // names of our own pages in the viewer
  const FILES_P = "chat:view",
    ACT_P = "activity:view",
    PV_P = "preview:",
    GIT_P = "git:view";
  // "<name>:view" is always a page, never a file
  const isPanelPath = p => p === PV_P || /^[a-z][a-z0-9-]*:view$/.test(String(p || ""));
  // the same list as SCRIPT_EXTS in safe.js
  const SCRIPT =
    /\.(bat|cmd|ps1|psm1|psd1|ps1xml|vbs|vbe|js|jse|mjs|cjs|wsf|wsh|ws|wsc|sct|hta|py|pyw|sh|bash|zsh|reg|inf|url|scf|vb|ahk|rb|pl|php|lua|command|tool|ksh|csh|tcsh|fish|applescript)$/i;
  // edit = built-in editor, ext = open with another app, more = the file menu, close = the whole viewer. Close is always there; what is
  // not listed is hidden, not greyed out.
  const E = ["edit", "ext", "more"],
    X = ["ext", "more"],
    M = ["more"],
    N = [];
  const ACTIONS = {
    loading: N, // no answer yet
    activity: N,
    files: N,
    preview: N,
    git: N,
    panel: N, // our own pages are no files
    error: N, // missing or refused
    text: E,
    markdown: E,
    table: E,
    json: E,
    script: E,
    svg: E,
    editor: E, // the pencil means "Done"
    "text-readonly": X, // saving would change characters
    "text-part": X, // over 2 MB: only the first and last part is shown
    big: X,
    image: X,
    pdf: X,
    audio: X,
    video: X,
    zip: X,
    archive: X,
    office: X,
    binary: X,
    program: M, // never started, so only the menu
  };
  const MODES = Object.keys(ACTIONS);
  // the kind of content, from the path and the program's answer (null while loading). editing = the editor is open
  function classify(path, o, editing) {
    if (path === ACT_P) return "activity";
    if (path === FILES_P) return "files";
    if (path === PV_P) return "preview";
    if (path === GIT_P) return "git";
    if (isPanelPath(path)) return "panel";
    if (!o) return "loading";
    const k = o.kind,
      p = String(o.path || path || "");
    if (k === "err") return "error";
    if (k === "big") return "big";
    if (k === "img") return /\.svg$/i.test(p) ? "svg" : "image";
    if (k === "svg") return "svg";
    if (k === "pdf" || k === "audio" || k === "video" || k === "zip" || k === "archive" || k === "office") return k;
    if (k === "bin") return o.risky && !SCRIPT.test(p) ? "program" : "binary";
    if (k !== "text") return "binary";
    if (o.part) return "text-part";
    if (!o.editable) return "text-readonly";
    if (editing) return "editor";
    if (/\.(md|markdown)$/i.test(p)) return "markdown";
    if (/\.(csv|tsv|tab)$/i.test(p)) return "table";
    if (/\.(json|jsonc)$/i.test(p)) return "json";
    if (o.risky || SCRIPT.test(p)) return "script";
    return "text";
  }
  // the buttons for a kind; risky = scripts and programs, which are never run
  function actionsFor(mode, risky) {
    const a = ACTIONS[mode] || N,
      has = k => a.includes(k);
    return {
      edit: has("edit"),
      ext: has("ext"),
      more: has("more"),
      close: true,
      editOn: mode === "editor",
      tips: {
        edit:
          mode === "editor"
            ? osT("Done editing (back to the viewer; Ctrl+S saves)")
            : osT("Edit in Chilli (Ctrl+S saves)"),
        ext: risky
          ? osT("Open externally (scripts are never run: shown in Windows Explorer unless an editor is set)")
          : "Open externally (your editor or the default app)",
        more: osT("More: open with, copy path, show in Windows Explorer"),
        close: "Close all tabs (closes the viewer)",
      },
    };
  }
  // the title: name, folder as the small part, full path as the tooltip
  function titleFor(mode, path, leaf, dirOf) {
    if (mode === "activity") return { main: "Activity", sub: "", tip: "Activity: every tool call of this session" };
    if (mode === "preview") return { main: "Preview", sub: "", tip: osT("Localhost preview (Ctrl+Shift+U)") };
    if (mode === "git") return { main: "Git", sub: "", tip: "Commits, changes and who changed each line" };
    if (mode === "files")
      return { main: "Files in this session", sub: "", tip: "Files and images this session mentioned or created" };
    if (mode === "panel") return { main: String(path).replace(/:view$/, ""), sub: "", tip: "" };
    return { main: leaf(path), sub: dirOf(path), tip: path };
  }
  const tabLabel = (p, leaf) =>
    p === FILES_P
      ? "Files"
      : p === ACT_P
        ? "Activity"
        : p === PV_P
          ? "Preview"
          : p === GIT_P
            ? "Git"
            : isPanelPath(p)
              ? String(p).replace(/:view$/, "")
              : leaf(p);
  const isFileTab = p => !!p && !isPanelPath(p);
  // which = "one", "others" (all but that tab) or "all". dirty = the tabs to ask about, next = the tab to show then, "" = close the viewer
  function closePlan(tabs, current, which, p, isDirty) {
    tabs = tabs.slice();
    const dirtyOf = L => L.filter(x => isDirty && isDirty(x));
    if (which === "all") return { close: tabs, dirty: dirtyOf(tabs), tabs: [], next: "", closeViewer: true };
    const i = tabs.indexOf(p);
    if (i < 0) return { close: [], dirty: [], tabs, next: current, closeViewer: false };
    if (which === "others") {
      const close = tabs.filter(x => x !== p);
      return { close, dirty: dirtyOf(close), tabs: [p], next: p, closeViewer: false };
    }
    const rest = tabs.filter(x => x !== p);
    if (!rest.length) return { close: [p], dirty: dirtyOf([p]), tabs: [], next: "", closeViewer: true };
    return {
      close: [p],
      dirty: dirtyOf([p]),
      tabs: rest,
      next: current === p ? rest[Math.min(i, rest.length - 1)] : current,
      closeViewer: false,
    };
  }
  const api = {
    FILES_P,
    ACT_P,
    PV_P,
    GIT_P,
    ACTIONS,
    MODES,
    isPanelPath,
    classify,
    actionsFor,
    titleFor,
    tabLabel,
    isFileTab,
    closePlan,
  };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  else root.ViewHdr = api;
})(typeof window !== "undefined" ? window : this);
