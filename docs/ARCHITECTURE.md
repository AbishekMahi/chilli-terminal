# Architecture

On Windows, Chilli is two processes that work together. Both are the same `Chilli.exe`.

```
Chilli.exe (window)  ── named pipe ──▶  Chilli.exe --daemon (session host)
  WinForms + WebView2                    ConPTY sessions, saved output per session
  page: web/*.js (xterm.js)              goes on when the window closes
```

## Window (`app/Ui*.cs`, `app/Program.cs`)

- A frameless WinForms window with one WebView2. The page is the `web/` folder, served from a virtual host name. It loads nothing from the internet.
- The page talks to the program with `postMessage`. Messages that start with a letter (`I` input, `A` acknowledge, `R` resize and so on) are terminal traffic. Everything else is a JSON command handled in `Control()` (`app/UiMessages.cs`).
- A second pipe lets `chilli.cmd --claude --cwd ...` ask the running window to open a session, so no second window starts.
- If the connection to the session host breaks, the window reconnects, starts a new host if needed and brings lost sessions back in the same place.
- State files in `%APPDATA%\Chilli` (`config.json`, `tabs.json`, `window.json` and others) are written through a temporary file and keep a `.bak` copy that is used when the file is damaged (`app/Safe.cs`).

## Session host (`app/Daemon.cs`, `app/Session.cs`, `app/Pty.cs`)

- Owns every pseudo console and its programs inside a Windows job object, so closing a session ends its programs.
- Keeps a limited amount of output per session. A window that connects gets that history first, then live output.
- Output is acknowledged by the window, so a fast program cannot flood it. Input goes through a queue per session, so a program that stops reading cannot block the host.

## Separate profiles (`app/Profile.cs`)

`CHILLI_PROFILE=<name>` (letters and digits, up to 16) gives a second Chilli its own window lock, pipes, session host and data. `CHILLI_DATA_DIR` picks its data folder. `scripts/test-instance.ps1` uses this to run a test build beside the installed one.

## Page (`web/`)

Plain scripts without a bundler, loaded in the order of `index.html`. `app.js` makes the sessions and handles the messages; `output.js`, `input.js`, `attention.js`, `viewer.js`, `explorer.js`, `keys.js` and others beside it each hold one part of the core. The other files add one feature each and extend functions by name. Settings pages register through `settingsSections` and `settingsPages`. Colours are CSS variables made from the theme, so a new theme needs only a list of colours.

`web/help-data.js` holds the in-app help. `scripts/gen-features.js` makes [FEATURES.md](FEATURES.md) and the manual behind `chilli-cli guide` from it.

## Features and their files

| Feature | Files |
|---|---|
| Claude Code sessions | Started with `--session-id` and a settings file that points the status line at `chilli-status.js`. It writes context and plan use to a file the host reads. |
| Session states and "Needs you" | `web/agents.js`, `web/agent-status.js`, `web/needsyou.js` ([AGENTS.md](AGENTS.md)) |
| Task queue, continue after a limit | Rules in `web/queue-model.js`, page in `web/queue.js`, sending in `app/Queue.cs`. The live program is checked before the text and again before Enter. |
| Activity and Files | `app/ActivityHost.cs`, `web/terminals.js`, `app/SessionFiles.cs`, `web/feed.js` |
| Git view | `app/GitTrust.cs` (allowed folders), `app/GitSafe.cs` (guarded runs), `app/GitHistory.cs`, `web/git-model.js`. It only reads. |
| Updates | `app/UpdateCore.cs` (list, download, checksum), `app/UpdateHost.cs`, `web/updates.js`; on a Mac also `app-mac/MacUpdate.cs` (unpack, check, swap) and `app-mac/MacHostCopy.cs` (the copy of the app that the session host runs from) |
| Agent access | Switches in `app/AgentAccess.cs`, pipe in `app/UiAgentCore.cs`, typing and reading in `app/UiDriveCore.cs` ([UI-AGENT-API.txt](UI-AGENT-API.txt)) |
| Watcher | `app/WatcherCore.cs`, `app/WatchPolicy.cs`, `app/WatcherRun.cs` |
| Localhost preview | `app/PreviewList.cs`, `app/PreviewPane.cs`, `app/PreviewRules.cs`, `app/PreviewUrl.cs`, `web/preview.js` ([BROWSER-DESIGN.txt](BROWSER-DESIGN.txt)) |
| Phone access | `app/RemoteServer.cs`, `app/RemoteCrypto.cs`, `app/RemoteLink.cs`, `app/PhoneCloudflare.cs`, `app/PhoneTailscale.cs`, `web/remote-page.js`, `web/remote-phone/` ([REMOTE-SECURITY.txt](REMOTE-SECURITY.txt)) |
| Local models | `app/LocalModels.cs` (rules and commands), `app/LocalProbe.cs` (asks the model programs), `app/LocalHost.cs`, `web/local.js` ([LOCAL-MODELS.md](LOCAL-MODELS.md)) |
| Built-in models | `app/EngineCore.cs` (rules), `app/EngineRun.cs` (the process), `app/EngineFiles.cs` (its download), `app/ModelHub.cs`, `app/ModelDownload.cs`, `app/ModelLibrary.cs`, `app/GgufFile.cs`, `app/ModelFit.cs`, `app/ModelsHost.cs`, `web/models.js` |
| Machines | `app/Machines.cs`, `app/MachineHub.cs`, `app/Sftp.cs` ([MACHINES-DESIGN.txt](MACHINES-DESIGN.txt)) |
| Memory panel | `app/Mem.cs`, `web/memory.js`: private memory of the window, each WebView2 process, the host and each session's programs |

## Mac (`app-mac/`)

`Chilli.Mac.csproj` compiles the shared files of `app/` and the page. `UiMac.cs` is the window (instead of `UiFrame.cs`, `UiShell.cs`, `UiWebView.cs` and the other Windows-only files), `MacPty.cs` with `native/chillipty.c` the terminal, `MacForms.cs` and `MacCompat.cs` stand in for the few Windows classes the shared code names. `native/guard.c` runs before .NET and drops variables that would load foreign code. See [MAC.md](MAC.md).
