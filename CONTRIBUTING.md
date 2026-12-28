# Contributing

Thank you for helping. Small, focused changes are the easiest to review. For a larger idea, please open an issue first.

## Report a bug

Open an issue with the Chilli version (Settings > About), your version of Windows or macOS, the steps, and what you expected. For a memory or speed problem, add what the memory panel shows. Remove names, paths and keys from screenshots.

For security problems, follow [SECURITY.md](SECURITY.md) instead.

## Build

**Windows** needs the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), the WebView2 Runtime (part of Windows 11) and [Node.js](https://nodejs.org) for the page tests.

```powershell
git clone https://github.com/AbishekMahi/chilli-terminal.git
cd chilli-terminal
dotnet build app\Chilli.csproj -c Release -o out
dotnet build tools\chilli-cli\chilli-cli.csproj -c Release -o out
```

**Mac:** see [docs/MAC.md](docs/MAC.md).

The interface in `web/` has no build step. Change a file, close the window and open it again.

## Try it beside your own Chilli

```powershell
powershell -NoProfile -File scripts\test-instance.ps1 -Visible
powershell -NoProfile -File scripts\test-instance.ps1 -Stop
```

This starts the build in `out` with its own settings, sessions and pipes (`CHILLI_PROFILE=test`), so your running sessions are not touched. Always test this way. Stopping the background part of your normal Chilli ends all its sessions.

## Where things are

| Path | What |
|---|---|
| `app/Ui*.cs` | the window. `UiMessages.cs` has the commands the page can call. |
| `app/Daemon.cs`, `app/Session.cs`, `app/Pty.cs` | the background part and its terminals |
| `app-mac/` | Mac window and terminal |
| `web/app.js` and the files beside it | terminals (`output.js`, `input.js`), panels, viewer, notifications: one file for each part |
| `web/chilli.css` | the look. Colours are CSS variables from the theme. |
| `web/help-data.js` | the in-app help |
| `tools/chilli-cli/` | the console tool |
| `tools/setup/` | the Windows installer |

[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) has the whole picture.

## Test

```powershell
node tests\test-help.js
node tests\test-ui-rules.js
dotnet run --project tests\cs\SafeTests.csproj -c Release
```

- `tests/test-*.js` are page tests. Those named `*-ui.js` need a test window and are started by the matching script in `scripts/`.
- `node scripts/test-page.js` runs all page tests that need no window.
- On a Mac, `node scripts/test-mac.js` runs the C# tests, and `scripts/run-window-tests-mac.js` tests the real app in a window you do not see ([docs/MAC.md](docs/MAC.md)).
- Use made-up names, `example.com` addresses and invented projects in tests, docs and screenshots. Never real customers, products, people or keys.
- A new feature, setting or shortcut needs an entry in `web/help-data.js`. Then run `node scripts/gen-features.js`, which writes [docs/FEATURES.md](docs/FEATURES.md) and the manual for agents. Do not edit those by hand.
- User-visible changes get a line in [CHANGELOG.md](CHANGELOG.md).

## Pull requests

- One topic each. Say which problem it solves and how you checked it.
- Interface changes follow [docs/UI-RULES.md](docs/UI-RULES.md). Look at them in a dark and a light theme, at 400 and 1440 px, and add a screenshot.
- Changes to pipes, command lines, file access, agent access or phone access follow [docs/SAFETY-RULES.md](docs/SAFETY-RULES.md).
- New dependencies need a reason. They must be free and open source, with their licence in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and `licenses/`.
- Match the style of the code around your change.

Your contribution is published under the [MIT license](LICENSE). Please follow the [code of conduct](CODE_OF_CONDUCT.md).
