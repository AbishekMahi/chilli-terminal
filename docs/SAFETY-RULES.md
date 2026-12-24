# Safety rules

Read this before you write code that decides what an agent, a phone or another program may see or do.

1. **Refuse when unsure.** A lookup that misses, a timeout, an exception or an unknown value means refuse or hide. Never start from "allowed". Write the refusal first.
2. **Decide where it happens.** Put the check into the code that writes to the terminal or reads the history, not into a client or an earlier step. Check again right before acting, or do both under one lock.
3. **Do not trust the clock.** Use sequence numbers ("read up to message N"), not times. What you knew before a reconnect, reload, navigation or dropped cache entry is unknown until it is read again.
4. **Mark data when it is created.** Store on the log line, request or frame whether it may be shown. Filter by that mark, never by position or time.
5. **Every parent counts.** A frame, session or pane is allowed only if everything above it is allowed. An unknown parent means no.
6. **Full tables hide.** When a limited table drops an entry, that entry becomes hidden or refused, never readable.
7. **A label is not proof.** A session created as a shell can run `claude`. Look at what is running now.
8. **Keep each call small.** A call that arranges the window must not be able to type, answer questions, click confirmations or read text. Each of these needs its own switch. So does anything that shows what is on the screen.
9. **Treat text as hostile.** Names, titles, paths, transcripts and terminal output can come from anyone. Show them with `textContent`, remove control and direction-changing characters, limit the length, accept only local drive paths, quote arguments through the existing builder and never pass them to a shell.
10. **Check who is on the other end.** Compare the user account and the exact program path of a pipe. A version or name that the other side reports proves nothing.
11. **Log without content.** Write the operation, ids and result. Never names, paths, typed text or secrets. Limit how often an agent can trigger anything.
12. **Test the refusals.** For each case that refuses or hides, write the test that fails if it would allow: a miss, an overflow, a reconnect, a change between check and action, an unknown kind.

A pull request that touches one of these areas should say what an attacker could try and what stops it. See also [SECURITY.md](../SECURITY.md).
