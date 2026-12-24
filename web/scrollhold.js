// Holds back terminal output while the wheel moves. Without a graphics card every changed terminal costs 3 to 9 ms per picture, and busy
// Claude sessions draw ten times a second, which takes the time the scrolling needs. Held text is written in one piece when the wheel
// rests (QUIET), after MAXHOLD, or at MAXCHARS, which is well under the 400000 characters the session host waits for.
// Pure rules; output.js writes. Tested by tests/test-scrollhold.js.
(function (root) {
  "use strict";
  const ScrollHold = {
    QUIET: 300,
    MAXHOLD: 1500,
    MAXCHARS: 256000,
    // wheelAt = the last turn of the wheel, q = what is held for the session or null. pass = never hold: the program itself uses the
    // wheel, or the terminal is at its last line
    shouldHold(now, wheelAt, q, pass) {
      return (
        !pass &&
        now - wheelAt < ScrollHold.QUIET &&
        !(q && (now - q.since >= ScrollHold.MAXHOLD || q.chars >= ScrollHold.MAXCHARS))
      );
    },
    push(q, data, now) {
      if (!q) q = { since: now, parts: [], chars: 0 };
      q.parts.push(data);
      q.chars += data.length;
      return q;
    },
    due(now, wheelAt, q, pass) {
      return !!q && !ScrollHold.shouldHold(now, wheelAt, q, pass);
    },
    // At the last line? A buffer that cannot be read counts as "no", so it is held like the others.
    atBottom(buf) {
      return !!buf && typeof buf.viewportY === "number" && typeof buf.baseY === "number" && buf.viewportY >= buf.baseY;
    },
    // the held text in order, and how many characters the session host must hear about
    take(q) {
      return { text: q.parts.join(""), chars: q.chars };
    },
  };
  if (typeof module !== "undefined" && module.exports) module.exports = ScrollHold;
  else root.ScrollHold = ScrollHold;
})(this);
