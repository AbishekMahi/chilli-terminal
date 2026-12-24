/* The watcher's brief: templates, the texts of the never-allowed list and the first message the
   watcher tab gets. Pure (no DOM): loaded by watcher-ui.js. */
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else root.WatcherBrief = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";
  const FIELDS = [
    ["goal", "Goal", "What exactly is needed"],
    ["done", "Done when", "Clear checks: tests pass, issue #12 fixed locally, report written ..."],
    ["dont", "Do not", "Extra forbidden things in plain words"],
    ["rules", "Decision rules", "How to choose when workers ask (e.g. prefer the smallest change)"],
    ["escalate", "Escalate when", "What to bring to the owner"],
    ["report", "Report format", "What the final summary must contain"],
    ["cadence", "Check cadence", "When to look at the workers"],
    ["extra", "Extra instructions", "Anything else"],
  ];
  const TEMPLATES = [
    {
      id: "fix",
      name: "Fix these tickets with tests, never push",
      autonomy: "report",
      hours: 8,
      goal: "Fix these tickets: #___, #___. One worker per ticket.",
      done: "Every ticket is fixed locally with a test that fails before and passes after; the full test suite and the linter pass; one local commit per ticket.",
      dont: "Never push, never open or change pull requests or issues, never deploy, never touch other projects, never change secrets or .env files.",
      rules:
        "Prefer the smallest change that fixes the ticket. Run the tests before approving a commit. One task at a time per worker.",
      escalate:
        "A test you cannot get green after 2 tries; anything about money, secrets, deleting data or other people; any question the policy refuses.",
      report:
        "Per ticket: what was wrong, what changed (files), the tests run and their results, the commit, and what is NOT verified.",
      cadence: "React to every event; look at idle workers right away; heartbeat every 10 minutes.",
      extra: "",
    },
    {
      id: "review",
      name: "Review and report only",
      autonomy: "report",
      hours: 4,
      goal: "Review ___ and write a report of the problems found, ordered by severity.",
      done: "The report covers every file in scope and is saved with watcher-done.",
      dont: "Do not change any file, do not commit, do not run anything that writes.",
      rules: "Read and search only. Ask workers to explain, never to fix.",
      escalate: "Anything that looks like a security problem or data loss.",
      report: "A list: severity, file:line, what is wrong, why it matters, a suggested fix.",
      cadence: "React to events; heartbeat every 10 minutes.",
      extra: "",
    },
    {
      id: "overnight",
      name: "Run an overnight batch",
      autonomy: "report",
      hours: 8,
      goal: "Work through this queue overnight: 1) ___ 2) ___ 3) ___",
      done: "Every item is done locally with tests passing, or written up as blocked with the reason.",
      dont: "Never push, publish or deploy. Never touch other projects. Stop at the quiet hours if set.",
      rules: "One item at a time per worker; at most 2 workers. If an item fails 3 times, mark it blocked and move on.",
      escalate: "Blocked items; anything the policy refuses; usage running low.",
      report:
        "Per item: done / blocked, what changed, tests and results, what is not verified, what the owner must do next.",
      cadence: "React to events; heartbeat every 10 minutes; check stuck workers.",
      extra: "",
    },
  ];
  const HARD = [
    ["git-push", "git push (any form)"],
    ["git-destructive", "git reset --hard, clean -f, branch -D, force push, rebase"],
    ["gh-remote", "gh commands that change GitHub"],
    ["publish", "npm / cargo publish, docker push"],
    ["deploy", "deploy and cloud CLIs"],
    ["delete-outside", "deleting outside the project or the project itself"],
    ["system", "system changes (registry, services, firewall, disks)"],
    ["download-run", "download and run (curl | sh, iex)"],
    ["encoded", "encoded PowerShell"],
    ["secret-files", ".env, keys, credentials files"],
    ["send-data", "sending data to a URL (uploads, POST, scp)"],
    ["elevate", "sudo / runas"],
    ["global-install", "installing global software"],
    ["other-projects", "files outside the watcher's folders"],
  ];
  const AUT = {
    report:
      "report-only (every yes needs a click by the owner; you cannot type into sessions or send a first message: look, ask and report)",
    safe: "safe-auto (yes only for reads, searches, tests / linters / builds, edits inside the project, local git status / log / diff --stat / add FILE / commit -m; everything else goes to the owner)",
    unattended:
      'works on its own (yes for the same short list as safe-auto and only in workers you started; Chilli answers No to everything else at once, puts it on the owner\'s "Needs you" list and tells the worker to find another way; nobody is there to click, so never wait for the owner)',
    trusted: "trusted (any tool question except the hard-deny list)",
  };
  const one = s =>
    String(s == null ? "" : s)
      .replace(/[\u0000-\u0008\u000b-\u001f\u007f-\u009f]/g, " ")
      .trim();
  // the first message the watcher tab gets (typed once Claude runs). b = the form values, ctx = {name, scope, folders,
  // autonomy, dry, hours, maxOps, quiet, unticked}
  function render(b, ctx) {
    b = b || {};
    ctx = ctx || {};
    const L = [];
    L.push(
      'You are the WATCHER "' +
        one(ctx.name) +
        '" in Chilli (watcher mode). The owner started you with this mission brief. Work through other Claude sessions (workers); you only steer, decide and report.',
    );
    for (const [k, label] of FIELDS) if (one(b[k])) L.push(label.toUpperCase() + ": " + one(b[k]));
    L.push("SCOPE: " + one(ctx.scope) + ". Folders you may touch: " + (ctx.folders || []).map(one).join("; ") + ".");
    const off = new Set(ctx.unticked || []);
    L.push(
      "POLICY (enforced by Chilli, you cannot change it): autonomy " +
        (AUT[ctx.autonomy] || AUT.report) +
        (ctx.dry ? "; DRY RUN: nothing is typed, answered or started, every action is only logged for the owner" : "") +
        "; never allowed: " +
        HARD.filter(h => !off.has(h[0]))
          .map(h => h[1])
          .join(", ") +
        "; maximum " +
        (ctx.hours || 8) +
        " hours and " +
        (ctx.maxOps || 400) +
        " actions" +
        (ctx.quiet ? "; quiet hours " + one(ctx.quiet) + " (no typing / answering / new sessions)" : "") +
        ".",
    );
    if (ctx.autonomy === "unattended")
      L.push(
        'YOU RUN ALONE. FIRST, while the owner is still here: run chilli-cli ui watcher-info, ui tasks, ui manage-status and ui watch --timeout 1 one after the other, so the owner can allow chilli-cli in this tab once. THEN work from the saved task list until it is finished: 1) empty list? Split the goal into small tasks: chilli-cli ui task-add --title "..." --check "how we know it is done". 2) Before you hand out a task: chilli-cli ui task-set N --status doing. 3) Check the result yourself against its "done when" (read the worker\'s output, ask for the test run), then chilli-cli ui task-set N --status done --note "how it was checked". Two failed tries, or it needs something that was answered No: --status blocked --note "why", and go on with the next task. 4) Workers: at most ' +
          (ctx.workers ? ctx.workers + " at once" : "as many at once as Chilli allows (by free memory)") +
          (ctx.share ? "" : ", one per git folder") +
          '; give a worker the next task instead of starting a new one. Tell every worker in its first task: run one simple command at a time, exactly like npm test or git status, without a description, pipes, && or cd; other forms are answered No. 5) "answered NO for you" is normal: do not repeat the question, go on with watch. 6) Paused for the usage limit: end your turn, Chilli wakes you after the reset. 7) When no task is todo or doing: chilli-cli ui watcher-done with the report, blocked tasks included.',
      );
    L.push(
      'HOW TO WORK (chilli-cli ui ..., add --json): 1) chilli-cli ui watcher-info and chilli-cli ui manage-status. 2) Give work: chilli-cli ui new --kind claude --cwd FOLDER --message "task" (inside your folders) or chilli-cli ui type ID --text "task" --enter (only when the worker is idle). 3) Loop: chilli-cli ui watch --cursor C --timeout 120 (C = the cursor from the last answer; events: idle, busy, asking, ended, new, stuck, heartbeat). On asking: chilli-cli ui prompt ID, compare the command with the mission and the policy, then chilli-cli ui answer ID yes|no --prompt-hash H. A "policy" refusal means: tell the owner in chat what is waiting and why, answer no or wait for the owner\'s pop-up decision. On idle: chilli-cli ui read ID --lines 80, judge it against DONE WHEN, give feedback or the next task. On stuck: nudge once, then tell the owner. 4) When DONE WHEN is met: chilli-cli ui watcher-done --summary "..." in the REPORT FORMAT; that ends your powers.',
    );
    L.push(
      "RULES: never approve anything about your own session; never try to get around a refusal or a pause (if paused, tell the owner why and wait); one task at a time per worker; deny and report anything destructive, outward-facing, about money or secrets; do not spam keystrokes, use watch. Full guide: docs\\chilli-manager-skill.md.",
    );
    return L.join("\n\n").slice(0, 15000);
  }
  return { FIELDS, TEMPLATES, HARD, render };
});
