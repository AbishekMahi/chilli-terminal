# chilli-cli ui: see and arrange the window

`chilli-cli ui` lets a script or an agent see what the Chilli window shows and change it: split a pane, focus, move, rename, group, open a file, change a setting. With their own switches it can also read other sessions and type into them.

## Switches

The switches are in Settings > System, and under **Agent access** in the status bar.

| Switch | Allows | At the start |
|---|---|---|
| Let an agent control the window | everything here except `ui enabled` | on |
| Let an agent see the window | `screenshot` | on |
| Let an agent type into sessions | `type`, `new` with a message | on |
| Let an agent read what is in sessions | `read`, `prompt` | on |
| Let an agent answer permission questions | `answer`, only for a [watcher](chilli-manager-skill.md) | off |

What you switch off stays off after a restart. All of them need the first one. When a switch is off, the command says `disabled` and ends with exit code 3.

## Arrange the window

```text
chilli-cli ui enabled                               is the switch on? (app, version)
chilli-cli ui state                                 sessions, groups, split views, panels (--json for data)
chilli-cli ui split ID --right|--below [--kind shell|claude] [--cwd DIR]     prints the new session id
chilli-cli ui focus ID
chilli-cli ui move ID --target ID2 --edge left|right|top|bottom          put a pane next to another pane
chilli-cli ui move ID --index N                     order in the list (0 = first)
chilli-cli ui move ID --group NAME | --none
chilli-cli ui close-pane ID                         refused when the window would ask first
chilli-cli ui rename ID NAME
chilli-cli ui rename-group OLD NEW
chilli-cli ui group ID NAME | --none
chilli-cli ui open-file PATH [--line N] [--editor]  a folder opens the folder view
chilli-cli ui panel explorer|viewer|activity|help on|off
chilli-cli ui settings                              settings an agent may change, their values and choices
chilli-cli ui set KEY VALUE | KEY --default
chilli-cli ui set mood NAME                         colours, text and background together; "ui action styleUndo" takes it back
chilli-cli ui set background NAME                   none, a drawn one, or own = the picture of the user
chilli-cli ui background FILE                       a PNG, JPEG or WebP picture on this computer; "ui action pictureBack" brings the user's own back
chilli-cli ui note TEXT [--group NAME] [--color C]  adds a quick note
chilli-cli ui actions                               buttons and menu entries an agent may use
chilli-cli ui action NAME [ARG]
chilli-cli ui processes [ID]                        programs of a session (names only)
chilli-cli ui screenshot [--full-page]              a PNG in a private folder, deleted after 10 minutes
```

All commands take `--json`. Names in the plain output have control characters replaced, so a session name cannot change your console.

## Your own session

Sessions started by Chilli have their own number in `CHILLI_SESSION_ID` (and `CHILLI_TAB_ID`):

```powershell
# a shell below this session, in the same folder
$new = chilli-cli ui split $env:CHILLI_SESSION_ID --below --cwd (Get-Location)

# open a report next to the terminal, at line 12
chilli-cli ui open-file C:\work\app\REPORT.md --line 12

# put the new session into a group
chilli-cli ui group $new Tests
```

A session made by `ui split` or `chilli-cli new` takes no `chilli-cli send` until you have clicked it once in the window.

## Work with other sessions

These run only from inside a Chilli session, and never on your own session.

```text
chilli-cli ui manage-status                                   every session: id, kind, state, folder, name
chilli-cli ui new --kind claude|shell --cwd DIR [--name N] [--message TEXT]
chilli-cli ui type ID [--text TEXT] [--keys Enter,Tab,Up,Down,Left,Right,Esc,Ctrl+C] [--enter]
chilli-cli ui wait ID [--until idle|asking|any] [--timeout 1..120]
chilli-cli ui read ID [--lines 1..200]                        known kinds of secrets are masked, 32 KB at most
chilli-cli ui prompt ID                                       the permission question a session shows
chilli-cli ui answer ID yes|no --prompt-hash H                the plain Yes, or No
```

Typing is refused while the session asks something, works, or while you are typing. A session cannot type back into one that typed into it. `answer yes` needs a watcher that you started.

## Suggest a launcher or a watcher

An agent can propose one; you decide in the window. These run only from inside a Chilli session and need "Let an agent control the window".

```text
chilli-cli ui suggest-launcher --name NAME --kind claude|shell|command [--cwd DIR] [--command TEXT]
              [--group NAME] [--message TEXT] [--options TEXT]
chilli-cli ui suggest-watcher --name NAME --goal TEXT [--done TEXT] [--dont TEXT] [--rules TEXT]
              [--escalate TEXT] [--report TEXT] [--cadence TEXT] [--extra TEXT] [--tasks TEXT]
              [--folder DIR ...] [--template 1|2|3]
```

The command answers at once: the suggestion is on screen and waits for you. There is no result to wait for.

- **Launcher:** the dialog shows every field in full and which session asks. "Add launcher" adds it to your launchers; it is not started. `--options` takes what a launcher allows, except skipping permission questions; "I understand" is never ticked for you. A missing folder is named and not created. An account folder cannot be suggested, because its settings and hooks would count: add one yourself in Settings > Launchers.
- **Watcher:** the usual start form opens, filled in, with a line saying which session suggested it. What it may decide, which sessions, the never-allowed list, hours and the other limits keep their defaults and cannot be suggested. A template gives its texts only. A folder reached through a link is shown as where it really leads (Mac) or refused (Windows). A whole drive or your home folder cannot be suggested.
- **Refused in both:** hidden characters, and a command or option that names a way to skip permission questions. A command is otherwise not checked: read it in the dialog.

Refused while a dialog or Settings is open or you are typing (`window_busy`), for a watcher, for a session a watcher steers or an agent started and you have not opened, and for a session with a local model.

## Exit codes and errors

| Exit code | Meaning | Codes |
|---|---|---|
| 0 | done | |
| 1 | error | `no_window`, `untrusted_window` (the pipe does not belong to the Chilli next to the tool), `bad_request`, `no_such_session`, `no_such_group`, `bad_response`, `internal` |
| 2 | timeout | `timeout` |
| 3 | refused | `disabled`, `refused`, `rate_limited`, `window_busy` (a dialog is open), `policy` (a watcher rule) |

## Limits

| What | Limit |
|---|---|
| Changes to the window | 30 a minute |
| New sessions | 20 an hour, 12 open at once from `ui new` |
| `type` | 10 a minute, 60 an hour |
| `read` | 120 an hour |
| `answer` | 20 an hour |
| `suggest-launcher`, `suggest-watcher` | 3 in 10 minutes, one on screen |
| `prompt`, `wait` | 60 a minute each, 2 waits at once |

## What agents cannot reach

The agent switches themselves, phone access, other machines, the questions before closing and pasting, and ending sessions. Each call is logged without names, paths or content in `logs\ui-agent-audit.log` in Chilli's local data folder.

The protocol is in [UI-AGENT-API.txt](UI-AGENT-API.txt).
