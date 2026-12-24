// Holds back the output of the terminals while the user scrolls (scrollhold.js has the rules and says why).
"use strict";
// polls (memory, usage, files) wait while something scrolls, so that their drawing does not disturb it
let scrollT = 0;
const scrolling = () => performance.now() < scrollT;
addEventListener(
  "wheel",
  () => {
    scrollT = performance.now() + 700;
  },
  { capture: true, passive: true },
);
addEventListener(
  "scroll",
  () => {
    scrollT = performance.now() + 700;
  },
  { capture: true, passive: true },
);
window.SCROLLFIX = { titleDedup: true, hold: true, altPass: true };
// wheelAt is only the wheel: "scroll" events also come when output moves a terminal.
// wheelTab = the terminal under the wheel, null when the wheel moves something else
let wheelAt = -1e9,
  holdT = 0,
  wheelTab = null;
addEventListener(
  "wheel",
  e => {
    wheelAt = performance.now();
    const g = e.target;
    wheelTab = g && g.nodeType === 1 ? tabs.find(t => t.el && t.el.contains(g)) || null : null;
  },
  { capture: true, passive: true },
);
// Held output is not on the screen yet: while t.hq exists, ui-agent.js calls the session "not known". The number of the program's
// last piece (uiSeq) counts only when the held text has been read by the terminal; until then it is counted in _pend.
// noAck: after a new connection to the session host its count starts at 0, and an answer for older text would push it below that.
function flushHold(t, noAck) {
  const q = t.hq;
  if (!q) return;
  t.hq = null;
  const r = ScrollHold.take(q),
    id = t.id,
    seq = q.seq;
  t._pend = (t._pend || 0) + 1;
  t.term.write(r.text, () => {
    t._pend--;
    if (!noAck) post("A" + id + "\n" + r.chars);
    if (seq != null && !(seq < (t._seqParsed || 0))) t._seqParsed = seq;
  });
  scanAttention(t, r.text);
}
const wheelIsProgram = t => {
  const m = t.term.modes;
  return (
    SCROLLFIX.altPass !== false &&
    (t.term.buffer.active.type === "alternate" || !!(m && m.mouseTrackingMode && m.mouseTrackingMode !== "none"))
  );
};
// The terminal under the wheel is not held while it is at its last line: it would look frozen. Scrolled-up terminals and all other
// sessions are held.
const wheelFollows = t => t === wheelTab && ScrollHold.atBottom(t.term.buffer.active);
const holdPass = t => wheelIsProgram(t) || wheelFollows(t);
// thrown away unread, but the host must still get its count, or it stops sending
const dropHold = t => {
  if (t.hq) {
    post("A" + t.id + "\n" + t.hq.chars);
    t.hq = null;
  }
};
function holdTick() {
  const now = performance.now();
  let any = false;
  for (const t of tabs)
    if (t.hq) {
      if (ScrollHold.due(now, wheelAt, t.hq, holdPass(t))) flushHold(t);
      else any = true;
    }
  if (!any) {
    clearInterval(holdT);
    holdT = 0;
  }
}
