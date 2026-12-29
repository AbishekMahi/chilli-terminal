/* Launchers that start by themselves, the small part that is always loaded: it asks the window for the list once, and loads the
   rest (schedule-model.js, schedule.js) only when there is one or the launchers in the settings are open. */
(function () {
  "use strict";
  // later than the sessions, so that "still busy" is known before anything starts
  const LOOK_MS = 8000;
  let ready = null;
  const withSchedules = () =>
    (ready ||= loadScript("schedule-model.js")
      .then(() => loadScript("schedule.js"))
      .then(() => window.Schedules)
      .catch(e => {
        ready = null;
        toast("Schedules could not load. Close Chilli's window and open it again.", "err");
        throw e;
      }));
  const go = f =>
    withSchedules()
      .then(f)
      .catch(() => {}); // already said in withSchedules
  // the places in the settings, filled when the rest is there
  window.scheduleSlot = (l, next) => {
    const slot = document.createElement("div");
    slot.className = "lsched";
    go(s => s.editor(slot, next, l));
    return slot;
  };
  window.schedulePause = () => {
    const slot = document.createElement("div");
    slot.className = "lspause";
    slot.hidden = true;
    go(s => s.pauseRow(slot));
    return slot;
  };
  window.scheduleTouched = l => window.Schedules && Schedules.touched(l);
  window.scheduleGone = l => window.Schedules && Schedules.gone(l);
  const route0 = window.route;
  window.route = function (o) {
    if (o && /^sched/.test(o.t)) {
      if (window.Schedules || (o.data && o.data.list.length)) go(s => s.message(o));
      return;
    }
    return route0.apply(this, arguments);
  };
  setTimeout(() => window.Schedules || J({ t: "schedLoad" }), LOOK_MS);
})();
