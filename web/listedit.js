// Rules for renaming and moving in the list of sessions, no DOM (tests/test-listedit.js). The list is drawn new when a Claude session
// gets another title, many times a minute. That would remove the box the user types in, or the row being dragged, which ends both. So a
// redraw waits until they are done.
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else root.ListEdit = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";
  // editing = a name is being typed and its box is still there; dragging = a drag from the list; pressed = the button went down in the list
  // and is not up yet, because without the pressed element the browser sends no click. A forgotten "editing" cannot stop the list: no box,
  // so it draws.
  function shouldDefer(s) {
    return !!(s && ((s.editing && s.editorInList) || s.dragging || s.pressed));
  }

  // how = "enter", "escape" or "blur" (clicked away). Gives {commit, name, custom}. An empty name goes back to the automatic one.
  function tabRename(how, value, current) {
    if (how === "escape") return { commit: false };
    const v = String(value == null ? "" : value).trim();
    if (v === String(current == null ? "" : current).trim()) return { commit: false };
    return { commit: true, name: v, custom: !!v };
  }

  // only a new name that no other group has
  function groupRename(how, value, old, existing) {
    if (how === "escape") return { commit: false };
    const v = String(value == null ? "" : value).trim();
    if (!v || v === old || (existing || []).includes(v)) return { commit: false };
    return { commit: true, name: v };
  }

  // moves the sessions of group g before or after those of group target. groupOf(id) is a name or "".
  function moveGroupBlock(items, groupOf, g, target, after) {
    const block = items.filter(id => groupOf(id) === g);
    if (!block.length || g === target) return items.slice();
    const rest = items.filter(id => groupOf(id) !== g);
    const tb = rest.filter(id => groupOf(id) === target);
    let j = rest.length;
    if (tb.length) j = after ? rest.indexOf(tb[tb.length - 1]) + 1 : rest.indexOf(tb[0]);
    rest.splice(j, 0, ...block);
    return rest;
  }

  // the same in the saved order of the groups
  function moveInOrder(order, g, target, after) {
    const o = (order || []).filter(x => x !== g);
    const ti = o.indexOf(target);
    o.splice(ti < 0 ? o.length : ti + (after ? 1 : 0), 0, g);
    return o;
  }

  return { shouldDefer, tabRename, groupRename, moveGroupBlock, moveInOrder };
});
