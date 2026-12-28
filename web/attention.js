// Does a session wait for an answer, is it working, has it finished? Read from the screen and the flow of output.
"use strict";
// questions of Claude Code and y/n questions, looked for on the screen after the output has settled
const ATTN_RE =
  /Do you want to |Would you like to proceed|Ready to code\?|tell Claude what to do differently|Yes, and don't ask again|\(y\/n\)|Allow this|waiting for (?:your )?(?:input|permission|approval)/i;
// Wider: input would answer something (first-run screens, menus, y/n and password prompts). Only ever used to refuse the input of
// an agent (ui-agent.js), never for "needs you", because a numbered list in a reply matches too. The text must equal
// UiFence.AttnPattern in app/UiFence.cs, a test compares them. Menus with numbers are found by fenceSelector.
const FENCE_RE =
  /Do you want to |Would you like to proceed|Ready to code\?|tell Claude what to do differently|Yes, and don't ask again|\(y\/n\)|Allow this|waiting for (?:your )?(?:input|permission|approval)|Do you trust|trust the files|Yes, proceed|Yes, I accept|Enter to confirm|Esc to cancel|Press Enter to continue|Select login method|\[Y\/n\]|\[y\/N\]|Overwrite|[Pp]assword[^\n]{0,40}:\s*$|\[sudo\] password|Enter to select|to navigate|Use this and all future MCP servers|Confirm \[Y\] Yes \[A\] Yes to All|\(yes\/no|\[Y\]\s+Yes\b|\[A\]\s+Yes to All|\[N\]\s+No\b|\(default is "|Are you sure you want to/i;
// A menu with numbers: a ❯ or > in front of any numbered line, or a "1. x" with a "2. y" anywhere below it. A "1." alone in a reply
// is none. The same rule as UiFence.Selector in app/UiFence.cs.
function fenceSelector(lines) {
  const one = /^\s*[❯>]?\s*1\.\s+\S/,
    two = /^\s*[❯>]?\s*2\.\s+\S/,
    marked = /^\s*[❯>]\s*\d+\.\s+\S/;
  for (let i = 0; i < lines.length; i++) {
    if (marked.test(lines[i])) return true;
    if (one.test(lines[i])) for (let k = i + 1; k < lines.length; k++) if (two.test(lines[k])) return true;
  }
  return false;
}
// A question for a password, passphrase or PIN where the input goes: the line of the cursor, or the last line that is not empty.
// The same rule as UiFence.SecretNearInput.
const FENCE_SECRET = /password|passphrase|\bPIN\b/i;
function fenceSecret(t) {
  const b = t.term.buffer.active;
  let y = b.baseY + b.cursorY,
    s = "";
  for (let i = y; i >= 0 && i >= y - 8; i--) {
    const l = b.getLine(i);
    if (!l) break;
    s = l.translateToString(true) + s;
    if (!l.isWrapped) break;
  }
  if (FENCE_SECRET.test(s)) return true;
  const L = screenLines(t, false);
  for (let i = L.length - 1; i >= 0; i--) if (L[i].trim()) return FENCE_SECRET.test(L[i]);
  return false;
}
const ATTN_SETTLE_MS = 350,
  ATTN_LATEST_MS = 1500; // a program that keeps drawing is looked at anyway
function scanAttention(t, data) {
  if (t.replay) return;
  const now = performance.now();
  if (!t.attnT) t.attnSince = now;
  clearTimeout(t.attnT);
  t.attnT = setTimeout(
    () => {
      t.attnT = 0;
      checkAttention(t);
    },
    Math.max(0, Math.min(ATTN_SETTLE_MS, t.attnSince + ATTN_LATEST_MS - now)),
  );
}
// The first row where a question counts. In a plain shell only the end of the screen: text further up was printed by a command.
function questionStart(t, lines) {
  const SHELL_QUESTION_ROWS = 8;
  if (t.agentExe || t.kind === "claude") return 0;
  let i = lines.length;
  for (let n = 0; i > 0 && n < SHELL_QUESTION_ROWS; i--) if (lines[i - 1]) n++;
  return i;
}
// The whole screen and at least the last 24 lines (a small pane can have the question just above its screen), with wrapped rows
// joined. both: also the buffer that is not shown, because a full-screen program has its own. Throws when it cannot be read.
function screenLines(t, both) {
  const B = t.term.buffer,
    out = [];
  const bufs = [B.active];
  if (both) {
    if (B.normal && B.normal !== B.active) bufs.push(B.normal);
    if (B.alternate && B.alternate !== B.active) bufs.push(B.alternate);
  }
  for (const b of bufs) {
    const end = b.length;
    let i = Math.max(0, Math.min(b.baseY, b.length - 24));
    while (i > 0 && b.getLine(i) && b.getLine(i).isWrapped) i--;
    let cur = null;
    for (; i < end; i++) {
      const l = b.getLine(i);
      if (!l) continue;
      const s = l.translateToString(true);
      if (l.isWrapped && cur !== null) cur += s;
      else {
        if (cur !== null) out.push(cur);
        cur = s;
      }
    }
    if (cur !== null) out.push(cur);
  }
  return out;
}
function checkAttention(t) {
  try {
    const lines = screenLines(t).map(x => x.trim());
    t.attnErr = false;
    // {waiting, sig, text} when the program is known, else null
    const look = window.agentLook ? agentLook(t) : null;
    const from = questionStart(t, lines);
    const idx =
      look || (window.AgentStatus && AgentStatus.atShell(lines))
        ? -1
        : lines.findIndex((x, i) => i >= from && ATTN_RE.test(x));
    if (look ? !look.waiting : idx < 0) {
      if (t.asking) {
        t.asking = false;
        t.attnSig = "";
        drawCards();
        if (window.agentChanged) agentChanged(t);
      }
      return;
    }
    const sig = look ? look.sig : lines[idx];
    if (t.attnSig === sig) return;
    t.attnSig = sig;
    if (!t.asking) t.askSince = Date.now();
    t.asking = true;
    drawCards();
    const ctx = lines.slice(Math.max(0, idx - 3), idx + 1).filter(x => x && !/^[─│╭╰┌└\s]+$/.test(x));
    t.askText = look ? look.text : ctx.join(" · ").slice(0, 180);
    if (window.agentChanged) agentChanged(t);
    notify("ask", t, t.askText);
    if (!document.hasFocus()) J({ t: "flash" });
  } catch (e) {
    // cannot be read: ui-agent.js then treats the session as "not known"
    t.attnErr = true;
  }
}

let watch = null;
function noteOutput(t, n) {
  t.trimmed = false;
  if (t.replay) return;
  const now = performance.now();
  // drawing again after a resize or at the start is no work
  if (now < (t.quietUntil || 0) || now < 15000) {
    t.lastOut = now;
    return;
  }
  // a pause ends the burst
  if (now - (t.lastOut || 0) > 1500) {
    t.burst = 0;
    t.burstStart = now;
  }
  t.lastOut = now;
  t.burst += n;
  // the program itself says what it is doing (needsyou.js)
  if (t.av) return;
  if (
    CFG.notifyOnIdle &&
    !t.busy &&
    t.burst > 1200 &&
    now - t.burstStart > 2500 &&
    (t !== active || !document.hasFocus())
  ) {
    t.busy = true;
    t.busySince = now;
    t.done = false;
    drawCards();
    if (!watch) watch = setInterval(checkIdle, 1000);
  }
}
function checkIdle() {
  let any = false;
  const now = performance.now();
  for (const t of tabs)
    if (t.busy && !t.av) {
      if (now - t.lastOut > CFG.idleSeconds * 1000) {
        t.busy = false;
        t.done = true;
        t.burst = 0;
        drawCards();
        if (window.agentFinished) agentFinished(t);
        if (!document.hasFocus()) J({ t: "flash" });
        if (performance.now() > 12000 && now - (t.busySince || now) > 15000) notify("done", t, lastLine(t));
      } else any = true;
    }
  if (!any) {
    clearInterval(watch);
    watch = null;
  }
}
