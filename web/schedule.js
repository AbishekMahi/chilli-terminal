/* Launchers that start by themselves: the choice in Settings > Launchers, and the start when the time has come. The window
   keeps the list and gives each time out once (app/Schedule.cs); the calendar is in schedule-model.js. Only a hand in the settings
   sets a time: nothing here is called for an agent, a config file or a suggestion. */
(function () {
  "use strict";
  const M = window.ScheduleModel,
    LOOK_AGAIN_MS = 3600000, // the time zone can change on a trip
    SAVE_MS = 400;
  let state = { paused: false, list: [] },
    known = false;
  const asked = new Map(), // launcher id -> {slot, text}: what was asked for
    sealed = new Map(), // launcher id -> its text before the edit that is going on
    problems = new Map(), // launcher id -> why its time was refused or turned off
    draws = new Set(), // what is on the settings page
    saves = new Map(); // launcher id -> timer of an edit
  const el = (tag, cls, txt) => {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (txt !== undefined) e.textContent = txt;
    return e;
  };
  const launchers = () => {
    const v = store.get("launchers", []);
    return Array.isArray(v) ? v.filter(x => x && typeof x === "object") : [];
  };
  const ruleOf = id => state.list.find(r => r.id === id);
  // everything a start uses: when something else changes a launcher, its time no longer fits to it
  const textOf = l =>
    JSON.stringify(
      [l.kind || "claude", l.name, l.folder, l.cmd, l.prompt, l.group, l.account].map(x => String(x || "").trim()),
    );
  // why a launcher may not start without a click, "" = it may
  function blocked(l) {
    const bad = launcherProblem(l);
    if (bad) return bad;
    if ((l.kind || "claude") === "claude") {
      const p = parseLauncherOptions(l.cmd);
      if (p.skip) return "It skips permissions, so it needs your click each time.";
      if (p.dirs.length) return "--add-dir needs your click each time.";
      if (!(l.prompt || "").trim()) return "Write a first message, so that Claude has something to do.";
    } else if (l.kind === "command" && !(l.cmd || "").trim()) return "Write the command to run.";
    return "";
  }

  /* ---------- the start ---------- */
  function plan() {
    if (!known) return;
    const now = Date.now(),
      all = launchers();
    for (const r of state.list) {
      const l = all.find(x => x.id === r.id);
      if (!l) {
        J({ t: "schedDrop", id: r.id });
        continue;
      }
      const d = state.paused ? null : M.due(r, now);
      if (!d || (asked.get(r.id) || {}).slot === d.slot) continue;
      asked.set(r.id, { slot: d.slot, text: textOf(l) });
      J({ t: "schedTake", id: r.id, slot: d.slot, missed: d.missed, launcher: textOf(l) });
    }
    const at = M.wake(state, now);
    J({ t: "schedTimer", at: at && Math.min(at, now + LOOK_AGAIN_MS) });
  }
  function tell(t, text) {
    toast(text);
    delete LASTN[(t ? t.id : 0) + ":schedule"];
    notify("schedule", t, text);
  }
  function taken(o) {
    const l = launchers().find(x => x.id === o.id),
      r = ruleOf(o.id);
    if (!l || !r) return;
    const name = l.name || "Untitled launcher";
    if (!o.ok) {
      const said = {
        changed: "something else changed this launcher. Check it in Settings > Launchers.",
        settings: "the settings for Claude or the shell changed. Turn it off and on again in Settings > Launchers.",
        skips: "it switches off the permission questions, so it needs your click.",
      }[o.why];
      if (said) tell(null, name + " did not start: " + said);
      return;
    }
    if (o.missed)
      return tell(null, name + " did not start at " + M.when(o.slot, Date.now()) + ": Chilli was not running.");
    const mark = (kind, text, session) =>
      J({ t: "schedMark", id: o.id, slot: o.slot, kind, text: text || "", session });
    const no = (kind, why) => {
      mark(kind, why);
      tell(null, name + (kind === "busy" ? " was skipped: " : " did not start: ") + why);
    };
    const why = blocked(l);
    if (why) return no("failed", why);
    if (textOf(l) !== (asked.get(o.id) || {}).text) return no("changed", "something else changed this launcher");
    const wait = M.waits(r.open, id => byId[id]);
    if (wait) return no("busy", wait);
    const t = runLauncher(l, { byItself: true });
    if (!t) return mark("failed", "");
    mark("started", "", t.id);
    tell(t, name + " started by itself");
  }

  /* ---------- the settings ---------- */
  const KINDS = [
    ["off", "Off"],
    ["daily", "Every day"],
    ["work", "Monday to Friday"],
    ["days", "On chosen days"],
    ["hours", "Every few hours"],
  ];
  const HOURS = [1, 2, 3, 4, 6, 8, 12, 24];
  const select = (label, entries, value) => {
    const w = el("label", "lf"),
      s = el("select");
    for (const [v, text] of entries) s.append(new Option(text, v, false, String(v) === String(value)));
    w.append(el("span", "", label), s);
    return [w, s];
  };
  const stopSave = l => {
    clearTimeout(saves.get(l.id));
    saves.delete(l.id);
  };
  // edit: only the launcher was changed, its time stays
  function put(l, rule, edit) {
    stopSave(l);
    problems.delete(l.id);
    const text = textOf(l);
    J({ t: "schedPut", rule: { id: l.id, ...rule }, launcher: text, was: sealed.get(l.id) || text, edit: !!edit });
    sealed.set(l.id, text);
  }

  function editor(slot, next, l) {
    let shape = "",
      byDays = false; // chosen days stay buttons, also when they are Monday to Friday
    if (!saves.has(l.id)) sealed.set(l.id, textOf(l));
    const draw = () => {
      const r = ruleOf(l.id),
        why = problems.get(l.id) || "",
        now = Date.now();
      next.textContent = r
        ? [
            blocked(l) ? "Does not start by itself: " + blocked(l) : "",
            state.paused ? "Paused" : "Next: " + M.when(M.next(r, now), now),
            r.result ? "Last: " + M.resultText(r, now) : "",
          ]
            .filter(Boolean)
            .join(" · ")
        : why;
      next.title = next.textContent;
      next.hidden = !next.textContent;
      // the fields are made again only when they show something else, so the one in use keeps the keyboard
      const s = JSON.stringify(r ? [r.every, r.days, r.at, r.hours] : 0);
      if (s !== shape || (why && !r)) fields(r); // refused: the choice goes back to Off
      shape = s;
      slot.querySelector(".lerr").textContent = why;
    };
    function fields(r) {
      const focus = slot.contains(document.activeElement) ? document.activeElement.dataset.part : "";
      let kind = r && r.every === "days" && byDays ? "days" : M.kind(r),
        days = r && r.every === "days" ? [...r.days] : [...M.WORK],
        at = (r && r.at) || "09:00",
        hours = (r && r.hours) || 6;
      const line = el("div", "lwhen"),
        err = el("div", "lerr"),
        [kindBox, kindSel] = select("Start by itself", KINDS, kind),
        extra = el("div", "lwhat");
      err.setAttribute("role", "alert");
      kindSel.dataset.part = "kind";
      const save = () => {
        err.textContent = "";
        if (kind === "off") {
          stopSave(l);
          problems.delete(l.id);
          return void J({ t: "schedDrop", id: l.id });
        }
        const why = blocked(l);
        if (why) {
          err.textContent = why;
          kindSel.value = kind = "off";
          return parts();
        }
        const chosen = kind === "daily" ? M.ALL : kind === "work" ? M.WORK : days;
        if (kind === "days" && !days.length) return void (err.textContent = "Choose at least one day.");
        if (kind !== "hours" && !/^\d\d:\d\d$/.test(at)) return void (err.textContent = "Choose a time.");
        put(l, kind === "hours" ? { every: "hours", hours, days: [], at } : { every: "days", days: chosen, at, hours });
      };
      const parts = () => {
        extra.textContent = "";
        if (kind === "off") return;
        if (kind === "hours") {
          const [box, sel] = select(
            "Hours between",
            HOURS.map(h => [h, h === 1 ? "1 hour" : h + " hours"]),
            hours,
          );
          sel.dataset.part = "hours";
          sel.onchange = () => {
            hours = +sel.value;
            save();
          };
          return extra.append(box);
        }
        const box = el("label", "lf"),
          time = el("input");
        time.type = "time";
        time.value = at;
        time.dataset.part = "at";
        time.onkeydown = e => e.stopPropagation();
        time.onchange = () => {
          at = time.value.slice(0, 5);
          save();
        };
        box.append(el("span", "", "At"), time);
        extra.append(box);
        if (kind !== "days") return;
        const row = el("div", "ldays");
        row.setAttribute("role", "group");
        row.setAttribute("aria-label", "Days");
        for (const d of [1, 2, 3, 4, 5, 6, 0]) {
          const b = el("button", "pill", M.DAY_NAMES[d]);
          b.type = "button";
          b.dataset.part = "day" + d;
          b.setAttribute("aria-pressed", days.includes(d));
          b.onclick = () => {
            days = days.includes(d) ? days.filter(x => x !== d) : [...days, d];
            b.setAttribute("aria-pressed", days.includes(d));
            save();
          };
          row.append(b);
        }
        extra.append(row);
      };
      kindSel.onchange = () => {
        kind = kindSel.value;
        byDays = kind === "days";
        parts();
        save();
      };
      line.append(kindBox, extra);
      parts();
      const hint = el(
        "p",
        "lhint",
        "Chilli must be open and the computer awake. It opens in the background; up to 2 hours late it still starts. If it uses the browser while you are away, turn on Settings > Preview > Agents may use the browser in every session. Files in the folder, for example .claude/settings.json, can change what Claude may do while nobody watches.",
      );
      slot.replaceChildren(line, err, hint);
      const back = focus && slot.querySelector('[data-part="' + focus + '"]');
      if (back) back.focus();
    }
    show(slot, draw);
  }
  function pauseRow(slot) {
    show(slot, () => {
      slot.hidden = !state.list.length;
      const b = el("button", "pill", state.paused ? "Continue" : "Pause all");
      b.type = "button";
      b.onclick = () => J({ t: "schedPause", on: !state.paused });
      const words = state.restored
        ? "Paused: the list was damaged and comes from an older copy. Check the times, then click Continue."
        : state.paused
          ? "Paused: no launcher starts by itself."
          : state.list.length === 1
            ? "1 launcher starts by itself."
            : state.list.length + " launchers start by themselves.";
      const had = slot.contains(document.activeElement);
      slot.replaceChildren(el("span", "", words), b);
      if (had) b.focus();
    });
  }
  // the page of the settings is made anew now and then: what is gone from it is forgotten at the next drawing
  function show(slot, draw) {
    draws.add({ slot, draw });
    if (known) draw();
    else J({ t: "schedLoad" });
  }

  window.Schedules = {
    editor,
    pauseRow,
    // the user changed the launcher in the settings: its time stays
    touched(l) {
      if (!ruleOf(l.id)) return;
      clearTimeout(saves.get(l.id));
      saves.set(
        l.id,
        setTimeout(() => flush(l), SAVE_MS),
      );
    },
    gone(l) {
      stopSave(l);
      J({ t: "schedDrop", id: l.id });
    },
    message(o) {
      if (o.t === "schedTaken") return taken(o);
      if (o.t === "schedData") {
        if (o.data.restored && !state.restored)
          tell(
            null,
            "Launchers do not start by themselves now: the list was damaged. Check it in Settings > Launchers.",
          );
        state = o.data;
        known = true;
        if (o.why) {
          problems.set(o.id, o.why);
          toast(o.why, "err");
        }
        for (const d of draws)
          if (d.slot.isConnected) d.draw();
          else draws.delete(d);
      }
      plan();
    },
  };
  function flush(l) {
    saves.delete(l.id);
    const r = ruleOf(l.id);
    if (r) put(l, { every: r.every, days: r.days, at: r.at, hours: r.hours }, true);
  }
  addEventListener("pagehide", () => {
    for (const l of launchers()) if (saves.has(l.id)) flush(l);
  });
})();
