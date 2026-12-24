/* Which programs Chilli knows as "agents" and how each one shows working / waiting / finished.
   Data only. To add an agent, copy one entry (or put the same thing in config.json under "agents": [ ... ]).
     id, name   short id; the name people see
     process    the program's .exe names (found in the session's process tree)
     app        the names it uses in program status reports (OSC 7501). These reports need nothing else below.
     title      patterns for the terminal title:  mine = it is this agent, waiting, working, resting
     screen     patterns for the last rows of the screen:  waiting, resting, limit, error
     buttons    true only when Chilli can read this agent's questions exactly (checked with the real program)
   Patterns are JavaScript regular expressions, upper/lower case ignored. Leave out what you do not know: Chilli then
   falls back to general signs (terminal notifications, common question texts, output that stops). */
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else root.AGENTS = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";
  return [
    // The title has a turning half circle while it works, and a star when it is idle or waiting
    {
      id: "claude",
      name: "Claude Code",
      process: ["claude.exe"],
      app: ["claude", "claude-code"],
      buttons: true,
      title: {
        mine: "^[\u2733\u2734\u2720-\u2767\u25d0-\u25d3\u2802\u2810]",
        working: "^[\u25d0-\u25d3\u2802\u2810]",
        resting: "^[\u2733\u2734\u2720-\u2767]",
      },
      screen: {
        waiting: ["\\besc to cancel$", "\\benter to (?:select|confirm)\\b"],
        resting: ["\\? for shortcuts", "\\besc to interrupt\\b", "\\bshift\\+tab to cycle\\b", "\\bmode on\\b"],
        limit: [
          "^\\W*(?:You.ve hit your .{0,40}limit|Claude usage limit reached|(?:Usage|Session|Weekly) limit reached)\\b",
        ],
        error: ["^\\W*API Error\\b"],
      },
    },
    // From its public source, not tried with the program: always sends status reports
    {
      id: "codex",
      name: "Codex",
      process: ["codex.exe"],
      app: ["codex", "codex-cli"],
      title: {
        mine: "^(?:\\[ [!.] \\] Action Required|[\u280b\u2819\u2839\u2838\u283c\u2834\u2826\u2827\u2807\u280f])",
        waiting: "^\\[ [!.] \\] Action Required",
        working: "^[\u280b\u2819\u2839\u2838\u283c\u2834\u2826\u2827\u2807\u280f]",
      },
      screen: {
        waiting: [
          "^\\W*(?:Would you like to (?:run the following command|make the following edits|grant these permissions|send input to)|Do you want to approve network access)",
        ],
      },
    },
    // From its public source, not tried with the program: always sends status reports
    {
      id: "opencode",
      name: "OpenCode",
      process: ["opencode.exe"],
      app: ["opencode"],
      title: { mine: "^(?:OpenCode$|OC \\| )" },
      screen: { waiting: ["^\\W*Permission required$"] },
    },
  ];
});
