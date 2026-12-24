# Rules for working on Chilli Terminal

For Claude Code and every other coding agent. People: start with [CONTRIBUTING.md](CONTRIBUTING.md). The details behind these rules are in [docs/ENGINEERING.md](docs/ENGINEERING.md); read it before you write code here.

Chilli is a terminal for Windows and macOS that runs many coding agent sessions, keeps them alive when the window closes, and shows which one needs you. People trust it with their work. Treat it like a product that millions use.

## Before you write code

1. Read the file you change and its callers. Search for something that already does the job before you add anything.
2. Say what must be true when you are done, and how you will check it.
3. Decide where it belongs (see the map). Code used by both systems goes into `app/`, never into two copies.
4. Code that touches files, processes, pipes, the network, the phone, agents or permissions: read [docs/SAFETY-RULES.md](docs/SAFETY-RULES.md) first, and get a separate security review after.

## Map

| Folder | What |
|---|---|
| `app/` | C# program: window, session host, everything that touches the system. Files named `*Host.cs` talk to the page; the logic beside them has no window code and is unit tested |
| `app-mac/` | What only the Mac needs. It compiles the shared files of `app/` |
| `web/` | The page: plain JavaScript, no framework, no build step. `*-boot.js` is small and always loaded; the rest loads on first use |
| `tools/` | `chilli-cli` and the Windows Setup program |
| `tests/` | `tests/cs` for C#, `tests/test-*.js` for the page |

## Never

- Break a running session. The window may end; the session host may not. Pipe names, the host protocol and the format of saved files only change in a way the previous version can live with.
- Fix one system and forget the other. Every shared change must build and pass its tests on Windows and macOS.
- Add a package, a framework, a build step, an account or a paid service without asking the maintainer.
- Put text from outside (files, git, terminals, the network) into HTML, a command line, a path or a URL without the helper made for it.
- Start git, a shell or any program outside the existing safe runners.
- Weaken or skip a test to make it pass. Say so if something was not tested.
- Commit secrets, personal data, local paths, screenshots with private content, logs, notes or generated files.
- Mention an AI tool as author or co-author in code, commits or pull requests.

## Always

- The smallest change that solves the whole problem. Remove what it makes unused.
- Fast and light: no work at start-up that can wait, no timer without a reason, no list or cache without a limit, nothing polling while the window is hidden.
- Clear words in the interface: short, sentence case, what happened and what to do next. Check it at 400 and 1440 pixels, dark and light, with the keyboard.
- Comments say why, in one short sentence, for a reader who does not know the history.
- Update `web/help-data.js` and `CHANGELOG.md` for everything a user can notice, then run `node scripts/gen-features.js`.

## Before you say it is done

```
npx prettier@3 --check "web/**/*.{js,css,html}" "tests/**/*.js"
dotnet csharpier --check app app-mac tools tests/cs
dotnet build app/Chilli.csproj -c Release -o out
dotnet run --project tests/cs/SafeTests.csproj -c Release
node scripts/test-page.js
```

All green, and you looked at the change in the running app. Report what you ran and what you did not.
