# Agents: how Chilli knows what a session is doing

Chilli shows whether a session is **working**, **needs you** or is **finished**. It never changes an agent's own settings.

## Signals, best first
1. **Status reports** (OSC 7501). The program says "working", "blocked" or "done" itself. Codex and OpenCode send these.
2. **The terminal title.** Claude Code turns a half circle while it works and shows a star when it rests or waits.
3. **The last rows on the screen**, for example "esc to cancel" under a question.
4. **Terminal notifications** (OSC 9 and OSC 777).
5. **General signs** for unknown programs: common question texts, and output that stops after a burst.

These signals only decide what is **listed**. Any program can print them, so none of them ever creates an answer button.

## Known agents (`web/agents.js`)

| Agent | Signal used | Answer buttons | Checked with the real program |
|---|---|---|---|
| Claude Code | title and screen | yes | yes, on Windows |
| Codex | status reports, title, screen | no, "Open session" | no, built from its public source |
| OpenCode | status reports, screen | no, "Open session" | no, built from its public source |

Claude Code can send status reports too, but on Windows the answer that switches them on arrives too late, so Chilli does not count on it.

## Add your own agent
Put it in `config.json`:

```json
"agents": [
  {
    "id": "myagent",
    "name": "My agent",
    "process": ["myagent.exe"],
    "title": { "working": "^\\* ", "waiting": "^\\? " },
    "screen": { "waiting": ["continue\\? \\(y/n\\)"], "limit": ["quota reached"] }
  }
]
```

- `process`: the program's `.exe` names. `app`: the name it uses in status reports.
- `title`: `mine` (this title belongs to the agent), `waiting`, `working`, `resting`.
- `screen`: lists for `waiting`, `resting`, `limit`, `error`. Only the last rows are read.
- Patterns are JavaScript regular expressions, upper and lower case ignored. A broken pattern is ignored.
- Limits: 20 agents, 12 patterns per list, 400 characters per pattern.
- An agent from `config.json` never gets answer buttons. An entry with a built-in id replaces the built-in one, buttons included.

## Entries from other parts of the app
Page code, such as the watcher, can show its own question in the same list:

```js
NeedsYou.put({ key, session, title, where, text, command, since, buttons: [{ label, main, fn }] });
NeedsYou.drop(key);
```

`session` replaces that session's own question while the entry exists. A button runs only for a real click. No pipe, command line or window action leads here.
