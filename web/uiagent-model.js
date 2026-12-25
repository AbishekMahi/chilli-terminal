/* Window control for agents: what the window looks like as data, and the actions that change it. Plain data and functions,
   loaded by ui-agent.js on the first state / action call, and by tests/test-uiagent.js in node with fixture data.
   buildState(snap)  -> the "state" data (docs/UI-AGENT-API.txt) from a snapshot of the page's own structures
   treeOut(node)     -> the pane tree (panetree.js, n-ary {d,c,r}) folded into the binary protocol shape
   exec(op,a,ctx)    -> Promise of {ok,data} / {ok:false,error,message}; every action calls the same functions the UI
                        uses (ctx gives them), so the UI's own guards (pane limits, room, confirmations) apply.
   No function here reads terminal text, types into a session or clicks a confirmation. */
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else root.UiAgentModel = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";
  const MAX_TABS = 500,
    MAX_NAME = 120,
    MAX_VIEWER = 50;
  const ok = data => ({ ok: true, data: data || {} });
  const fail = (error, message) => ({ ok: false, error, message: message || "" });
  const clean = (s, max) =>
    String(s == null ? "" : s)
      .replace(/[\u0000-\u001f\u007f-\u009f]/g, " ")
      .replace(/[\u200b-\u200f\u202a-\u202e\u2066-\u2069\ufeff]/g, "")
      .slice(0, max);
  // the same rule as safe.js isLocalDrivePath (a plain C:\ path); anything else is never reported
  const mac = () => !!(typeof window !== "undefined" && window.Os && window.Os.mac);
  const localPath = p =>
    mac()
      ? p && p.length <= 1024 && window.isLocalDrivePath(p)
        ? p
        : ""
      : typeof p === "string" &&
          p.length <= 1024 &&
          /^[A-Za-z]:[\\/]/.test(p) &&
          !/[\u0000-\u001f]/.test(p) &&
          !/^[A-Za-z]:[\\/]{2}/.test(p)
        ? p
        : "";

  const leafOf = p =>
    p
      ? String(p)
          .replace(/[\\/]+$/, "")
          .split(/[\\/]/)
          .pop() || ""
      : "";
  // n-ary {d,c,r} -> binary {type:"split",dir,share,a,b}: a = first child, b = the rest (a nested split of the same
  // direction with renormalised shares when more than two). Leaves are {type:"pane",session}.
  function treeOut(n, depth) {
    depth = depth || 0;
    if (!n || depth > 20) return null;
    if (typeof n.id === "number") return { type: "pane", session: n.id };
    const c = n.c || [],
      r = n.r || [];
    if (!c.length) return null;
    if (c.length === 1) return treeOut(c[0], depth + 1);
    const sum = r.reduce((a, b) => a + (+b || 0), 0) || 1,
      share = Math.round(((+r[0] || 0) / sum) * 1000) / 1000;
    const rest = c.length === 2 ? c[1] : { d: n.d, c: c.slice(1), r: r.slice(1) };
    return {
      type: "split",
      dir: n.d === "h" ? "right" : "down",
      share,
      a: treeOut(c[0], depth + 1),
      b: treeOut(rest, depth + 1),
    };
  }
  const leaves = (n, out) => {
    out = out || [];
    if (!n) return out;
    if (typeof n.id === "number") out.push(n.id);
    else (n.c || []).forEach(k => leaves(k, out));
    return out;
  };

  /* snap = {
       activeId, tabs:[{id,name,custom,kind,cwd,ended,busy,asking,group,viewKey}],   (tabs in the page's array order)
       views:[{key,tree,zoom,focus}], collapsed:{name:true}, window:{theme,renderer,tabStripPosition},
       panels:{explorer:{open,root}, viewer:{open,path,tabs:[path]}, activity:{open}, preview:{open}, help:{open}} } */
  function buildState(snap) {
    snap = snap || {};
    const tabs = (snap.tabs || []).slice(0, MAX_TABS);
    const views = (snap.views || []).filter(v => v && v.tree);
    const viewNo = new Map();
    views.forEach((v, i) => viewNo.set(v.key, i + 1));
    const outTabs = tabs.map(t => {
      const o = {
        // a title the user typed is shown; otherwise only the kind and the folder name (program-set titles can carry secrets)
        id: t.id,
        name: t.custom
          ? clean(t.name, MAX_NAME)
          : clean(
              (t.kind === "claude" ? "Claude" : "Shell") +
                (leafOf(localPath(t.cwd)) ? " - " + leafOf(localPath(t.cwd)) : ""),
              MAX_NAME,
            ),
        custom: !!t.custom,
        kind: t.kind === "claude" ? "claude" : "shell",
        cwd: localPath(t.cwd),
        alive: !t.ended,
        busy: !!t.busy,
        asking: !!t.asking,
        group: t.group ? clean(t.group, 64) : null,
        pinned: false,
        ...(t.doing ? { doing: clean(t.doing, 40) } : {}),
        ...(t.agent ? { agent: clean(t.agent, 40) } : {}),
        ...(t.title ? { title: clean(t.title, MAX_NAME) } : {}), // title: only while the user lets agents read
        inSplit: viewNo.has(t.viewKey),
        viewId: viewNo.has(t.viewKey) ? viewNo.get(t.viewKey) : null,
      };
      return o;
    });
    const groups = [],
      seen = new Map();
    for (const t of outTabs)
      if (t.group) {
        if (!seen.has(t.group)) {
          const g = {
            name: t.group,
            collapsed: !!(
              snap.collapsed &&
              Object.prototype.hasOwnProperty.call(snap.collapsed, t.group) &&
              snap.collapsed[t.group] === true
            ),
            tabIds: [],
          };
          seen.set(t.group, g);
          groups.push(g);
        }
        seen.get(t.group).tabIds.push(t.id);
      }
    const outViews = views.map((v, i) => {
      const ids = leaves(v.tree),
        focus = ids.includes(v.focus) ? v.focus : ids[0];
      return { id: i + 1, focusedSession: focus, zoomed: v.zoom ? focus : null, tree: treeOut(v.tree) };
    });
    const P = snap.panels || {},
      vw = P.viewer || {},
      vt = (vw.tabs || []).slice(0, MAX_VIEWER);
    const kindOf = p =>
      p === "chat:files" || /^chat/.test(p)
        ? "files"
        : p === "activity:view"
          ? "activity"
          : p === "preview:"
            ? "preview"
            : /:view$/.test(p)
              ? "panel"
              : "file";
    const leaf = p =>
      String(p)
        .replace(/[\\/]+$/, "")
        .split(/[\\/]/)
        .pop() || p;
    const viewer = {
      open: !!vw.open,
      active: vt.indexOf(vw.path),
      tabs: vt.map(p => {
        const k = kindOf(p),
          lp = k === "file" ? localPath(p) : "";
        const o = { kind: k, name: clean(k === "file" ? leaf(p) : k, MAX_NAME) };
        if (lp) o.path = lp;
        return o;
      }),
    };
    const W = snap.window || {};
    return {
      version: 1,
      window: {
        theme: clean(W.theme || "", 40),
        renderer: W.renderer === "dom" ? "dom" : "webgl",
        tabStripPosition: ["left", "top", "bottom", "right"].includes(W.tabStripPosition) ? W.tabStripPosition : "left",
      },
      ...(snap.open ? { open: snap.open.slice(0, 20).map(x => clean(x, 60)) } : {}),
      ...(snap.list
        ? {
            list: {
              arrange: clean(snap.list.arrange, 10),
              size: clean(snap.list.size, 10),
              line: clean(snap.list.line, 10),
            },
          }
        : {}),
      activeTab: snap.activeId || null,
      tabs: outTabs,
      groups,
      views: outViews,
      panels: {
        explorer: { open: !!(P.explorer || {}).open, root: localPath((P.explorer || {}).root) },
        viewer,
        activity: { open: !!(P.activity || {}).open },
        preview: { open: !!(P.preview || {}).open },
        help: { open: !!(P.help || {}).open },
      },
    };
  }

  /* ctx (the page's real functions; tests pass fakes):
       tab(id) -> tab | null, tabs() -> array, busy() -> reason | "" (a dialog / prompt / inline editor is open),
       activate(t), split(t, side, kind, cwd) -> Promise<newTab | {error}>, move(t, target, edge) -> Promise<{error}|void>,
       moveIndex(t, index), setGroup(t, name|""), renameGroup(old, name) -> bool, groupNames() -> [names],
       wouldAskClose(t) -> bool, closeTab(t), rename(t, name), openFile(path, line, mode, dir, by),
       panel(name, open) -> {error}|void, viewOf(t) -> view number | null, snapshot() -> snap */
  const CONTROL = ["split", "focus", "move", "close-pane", "rename", "rename-group", "group", "open-file", "panel"];
  async function exec(op, a, ctx) {
    a = a || {};
    if (op === "state") return ok(buildState(ctx.snapshot()));
    if (op === "sessions") return ok({ ids: ctx.tabs().map(t => t.id) });
    if (op === "check") {
      const w = ctx.busy();
      return w ? fail("window_busy", w) : ok({});
    } // before a screenshot: same modal rule
    if (!CONTROL.includes(op)) return fail("bad_request", "unknown op");
    if (ctx.enabled && !ctx.enabled())
      return fail("disabled", "disabled: the owner turned 'Let an agent control the window' off"); // a toggle-off wins over requests in flight
    const why = ctx.busy();
    if (why) return fail("window_busy", why);
    const need = k => {
      const t = ctx.tab(a[k]);
      return t;
    };
    const t = a.session != null ? need("session") : null;
    if (a.session != null && !t) return fail("no_such_session", "no session " + a.session);
    switch (op) {
      case "focus": {
        // focus moves the user's keyboard: never onto a prompt, never while the user types
        const why = typeof ctx.focusable === "function" ? ctx.focusable(t) : "the window cannot check this session";
        if (why) return fail("refused", why);
        ctx.activate(t);
        return ok({ session: t.id });
      }
      case "split": {
        if (t.ended) return fail("refused", "that session has ended");
        // the folder rule is the window's (C#): the session's start folder, links refused; the page's t.cwd is what the
        // terminal reported and is not trusted for it
        if (a.deadline && Date.now() > a.deadline)
          return fail("window_busy", "the request arrived too late; nothing was done");
        const r = await ctx.split(t, a.side, a.kind, a.cwd || "");
        if (!r || r.error) return fail("refused", (r && r.error) || "the split was not made");
        return ok({ newSession: r.id, view: ctx.viewOf(r) });
      }
      case "move": {
        if (a.target != null) {
          const tg = ctx.tab(a.target);
          if (!tg) return fail("no_such_session", "no session " + a.target);
          if (tg === t) return fail("bad_request", "a pane cannot move onto itself");
          const r = await ctx.move(t, tg, { left: "left", right: "right", top: "up", bottom: "down" }[a.edge]);
          if (r && r.error) return fail("refused", r.error);
          return ok({ session: t.id, view: ctx.viewOf(t) });
        }
        if (a.index != null) {
          ctx.moveIndex(t, a.index);
          return ok({ session: t.id, index: ctx.tabs().indexOf(t) });
        }
        ctx.setGroup(t, a.group || "");
        return ok({ session: t.id, group: a.group || null });
      }
      case "group":
        ctx.setGroup(t, a.group || "");
        return ok({ session: t.id, group: a.group || null });
      case "rename-group": {
        if (!ctx.groupNames().includes(a.group)) return fail("no_such_group", "no group with that name");
        if (ctx.groupNames().includes(a.name)) return fail("refused", "a group with the new name already exists");
        if (!ctx.renameGroup(a.group, a.name)) return fail("refused", "not renamed");
        return ok({ group: a.name });
      }
      case "rename":
        ctx.rename(t, a.name || "");
        return ok({ session: t.id, custom: !!a.name });
      case "close-pane": {
        if (ctx.tabs().length <= 1)
          return fail("refused", "the last session cannot be closed by an agent (closing it quits the window)");
        if (ctx.wouldAskClose(t))
          return fail(
            "refused",
            "the window would ask for confirmation (the session is running): only the owner can close it",
          );
        ctx.closeTab(t);
        return ok({ closed: t.id });
      }
      case "open-file": {
        const r = ctx.openFile(a.path, a.line || 0, a.mode || "viewer", !!a.dir, a.by || 0);
        if (r && r.error) return fail("refused", r.error);
        return ok({ opened: a.dir ? "folder" : a.mode || "viewer" });
      }
      case "panel": {
        const r = await ctx.panel(a.name, !!a.open);
        if (r && r.error) return fail("refused", r.error);
        return ok({ name: a.name, open: !!a.open });
      }
    }
    return fail("bad_request", "unknown op");
  }

  return { buildState, treeOut, exec, CONTROL };
});
