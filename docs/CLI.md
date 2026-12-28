# chilli-cli: use Chilli sessions from a console

`chilli-cli` lets a script, a build tool or an agent open a session in Chilli, type into it, wait for a result and read the screen. Every session it starts is a normal Chilli session: you can watch it and type into it too.

It talks to the running Chilli over a local pipe that only your own user account can open. It never starts Chilli, so open Chilli first.

You find it as `chilli-cli.cmd` in the Chilli folder. Sessions started by Chilli know the command without any setup, except in `cmd.exe`.

## Commands

```text
chilli-cli guide    [TOPIC or WORDS]             how to use Chilli: features, shortcuts, settings
chilli-cli status   [--json]                     profile, process id and number of sessions
chilli-cli list     [--json]                     id, name, kind, folder, alive, pid, size, exit code
chilli-cli new      [--kind shell|claude] [--cwd DIR] [--name NAME] [--cols N --rows N] [--json]
chilli-cli send     ID [TEXT] [--keys k1,k2] [--enter] [--json]
chilli-cli wait     ID (--match TEXT | --idle SECONDS) [--timeout SECONDS] [--new-only] [--json]
chilli-cli capture  ID [--lines N] [--screen] [--json]
chilli-cli resize   ID COLS ROWS [--json]
chilli-cli kill     ID [--json]
chilli-cli ui ...                                see and arrange the window: CLI-UI.md
chilli-cli preview ...                           open, read and use a web page of this PC: BROWSER-AGENT-API.txt
chilli-cli keys ...                              use saved API keys without seeing them: see below
chilli-cli help
```

Names for `--keys`: `enter tab esc space backspace up down left right home end pgup pgdn delete insert shift-tab` and `ctrl-a` to `ctrl-z`. `ctrl-c` interrupts a running command.

## Example: run tests in a new session and read the result

```text
chilli-cli new --cwd C:\work\app --name tests --json
  {"ok":true,"error":null,"data":{"id":1000000,"name":"tests",...}}
chilli-cli send 1000000 "npm test" --enter
chilli-cli wait 1000000 --match "Tests:" --timeout 600
chilli-cli capture 1000000 --lines 40
```

## API keys

The owner saves keys in Settings > API keys. `chilli-cli keys` uses them by name; it never prints one. It works only inside a Chilli session.

```text
chilli-cli keys list                             names, services and addresses for this project
chilli-cli keys call NAME METHOD PATH [BODY]     Chilli sends the request and prints the answer
chilli-cli keys run NAME[,NAME2] -- PROGRAM ...  starts one program with the keys as variables
```

- `call` goes only to the address saved with the key and follows no redirect. `PATH` starts with `/`. `BODY` is JSON; `-` reads it from the input. A status that is not 2xx gives exit code 1.
- `run` starts the program without a shell and passes on its exit code. The keys are replaced by their names in what it prints. The program itself can read them.
- The owner is asked in the window: once, always for this project, or not. A request that can change something is asked every time. After 100 seconds without an answer the command ends with exit code 3.
- No keys for sessions with a local model, for watchers and the sessions they steer, and for sessions an agent started that the owner has not opened.
- This keeps keys out of chats and logs by accident. It is no protection from a program that tries to get them.

## Output and exit codes

`--json` prints one line: `{"ok":true|false,"error":null|"code","data":...}`. On errors `data.message` says why.

| Exit code | Meaning |
|---|---|
| 0 | done |
| 1 | error |
| 2 | timeout: `wait` did not see the text or the quiet period in time. The session is still running. |
| 3 | refused by a safety rule |

Error codes: `no_daemon` (Chilli is not running), `host_too_old` (the background part is from an older version: restart Chilli), `host_busy` (four other requests are running), `untrusted_host` (the pipe does not belong to this Chilli), `no_such_session`, `session_exited` (`capture` still works), `bad_cwd`, `bad_key`, `too_large`, `bad_request`, `start_failed`, `timeout`, `session_asking`, `fence_unavailable`.

## When send is refused

`send` is the only command here that types. Before anything is typed, Chilli checks whether the session is waiting for a permission, an approval or another question.

- It asks something: `session_asking`, exit code 3. Answer it yourself in the window.
- Chilli cannot tell: `fence_unavailable`, exit code 3. The window is closed, did not answer in time or does not know the session. This holds for shells too, because a shell can run an agent.

There is no option that skips this check. The background part of Chilli does it for every write, so a program that uses the pipe directly gets the same answer. Typing in the window yourself and phone access are separate and not affected.

Send the text and `--enter` in one call. After an Enter, the next `send` waits until the session is idle again.

## How wait and capture work

- `wait --match TEXT` searches the saved output for plain text, not a pattern. Older output and the typed command itself count too. Add `--new-only` to look only at output that arrives after the wait starts.
- At most 8 `wait` commands can run at once. One more is refused with `busy`.
- `wait --idle N` returns after N seconds without output. A slow command that pauses can look finished.
- `capture` gives the text a person would see, without colours. `--screen` returns only the visible rows, `--lines N` the newest N lines. Unusual terminal sequences are ignored, and older output is laid out at the current width.

## Sessions and the window

- Sessions from `chilli-cli new` have ids from 1000000 up. An open window shows them at once, otherwise they appear when you open Chilli.
- `resize` has no effect while the window shows the session.
- `new --kind claude` uses `claude.command` and `claude.args` from your `config.json`. These sessions do not report exact context and plan numbers.

## Safety

- Only your own user account can open the pipe. The tool checks that the program behind it is this Chilli before it sends anything.
- `new` starts only your shell or Claude Code, never a command line you pass. `--cwd` must be an existing folder on a local drive.
- `send` takes at most 64 KiB. What you send appears in the session and its history, so never send passwords or tokens.
- `CHILLI_PROFILE` picks a separate Chilli, so a test profile never reaches your real sessions.

## The manual

`chilli-cli guide` explains how Chilli works and lists all topics. `chilli-cli guide phone`, or any other words, shows the matching ones. It is the same text as the help in the app and needs no open window.

A Claude Code session that Chilli starts may run `guide`, `ui help`, `ui state`, `ui actions` and `ui settings` without asking you. Everything else asks as usual. A deny rule in your own Claude Code settings stops these too.

## Starting sessions with chilli.cmd

`chilli.cmd` opens sessions through the window instead:

```text
chilli.cmd --cwd "C:\work\app"
chilli.cmd --claude --cwd "C:\work\app" --name "app" --prompt "Review my last commit"
```

`--split right` or `--split down` opens the session as a split of the focused pane. `--add-dir` and `--dangerously-skip-permissions` are not accepted here. They work only in launchers you made yourself.
