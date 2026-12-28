/* Settings > Launchers: how long Claude Code keeps conversations. The program reads and changes the one key of Claude Code's
   settings.json (app/ClaudeKeep.cs); the page shows the change first and writes only after a click. */
(function () {
  "use strict";
  const KEEP = [30, 90, 365, 3650];
  let row = null,
    pick = null,
    note = null;
  const el = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt !== undefined) e.textContent = txt;
    return e;
  };
  const ask = (op, days, stamp) => J({ t: "claudeKeep", op, days, stamp });
  window.claudeKeepRow = function () {
    row = el("div", "lc");
    row.id = "claudeKeep";
    note = el("p", "note", "Claude conversations: reading Claude Code's settings…");
    pick = el("select");
    pick.setAttribute("aria-label", "Days to keep Claude conversations");
    // nothing is chosen for the user: a number here would look like the current setting
    const none = el("option", "", "Choose…");
    none.value = "";
    pick.append(none);
    for (const d of KEEP) {
      const o = el("option", "", d + " days");
      o.value = d;
      pick.append(o);
    }
    const go = el("button", "pill", "Change…");
    go.disabled = true;
    pick.onchange = () => (go.disabled = !pick.value);
    go.onclick = () => ask("preview", +pick.value);
    const line = el("div", "lh");
    line.append(el("b", "", "Keep Claude conversations for"), pick, go);
    row.append(line, note);
    ask("get", 365);
    return row;
  };
  function show(o) {
    if (!note || !note.isConnected) return;
    const days = o.value === null || o.value === undefined ? "30 days (the default)" : cleanText(o.value, 20) + " days";
    note.textContent =
      o.problem && o.before === undefined
        ? o.problem
        : "Claude Code deletes conversations older than " +
          days +
          ". It reads this from its own settings and decides whether it follows it; other account folders have their own.";
  }
  function askChange(o) {
    if (o.problem) return toast(o.problem, "err");
    const change = el("textarea", "report");
    change.readOnly = true;
    change.rows = 3;
    change.value = (o.before ? "- " + o.before + "\n" : "") + "+ " + o.after;
    change.setAttribute("aria-label", "The change");
    showDialog(
      "Change Claude Code's settings?",
      [
        el(
          "p",
          "",
          "Only this line changes in " +
            cleanText(o.file, 300) +
            (o.before ? ". A copy of the file as it is now is kept beside it." : "."),
        ),
        change,
      ],
      [["Cancel"], ["Change", "go"]],
      1,
      i => {
        // only a real click of the user writes the file
        if (i === 1 && window.event && window.event.isTrusted) ask("apply", o.days, o.stamp);
      },
    );
  }
  const route0 = window.route;
  window.route = function (o) {
    if (!o || o.t !== "claudeKeep") return route0.apply(this, arguments);
    if (o.op === "preview") return askChange(o);
    if (o.op === "apply") toast(o.problem || "Claude Code's setting was changed", o.problem ? "err" : "ok");
    show(o);
  };
})();
