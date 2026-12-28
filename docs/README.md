# Chilli documentation

In the app, press `F1` for help on every feature, with *Try it* buttons.

## Using Chilli

| Document | What it covers |
|---|---|
| [Installing](../INSTALL.md) | Install, the Windows and Mac warnings, checksum, updating, removing |
| [Every feature](FEATURES.md) | What each feature does, how to use it, shortcuts and settings |
| [Agents](AGENTS.md) | How Chilli knows what a session is doing, and how to add your own agent |
| [chilli-cli](CLI.md) | Open and use sessions from a console or script |
| [Window commands](CLI-UI.md) | `chilli-cli ui`: arrange the window from a script or an agent |
| [Workspaces](WORKSPACES.md) | Save and reopen sets of sessions |
| [Browser preview](BROWSER.md) | Your local site and any website next to the terminal, pick and ask, and what agents may do there |
| [Local models](LOCAL-MODELS.md) | Start an agent with a model on your computer |
| [Phone access](REMOTE.md) | Read and answer your sessions from a phone |

## Instructions for your agent

| Document | What it covers |
|---|---|
| [chilli-cli skill](chilli-cli-skill.md) | How an agent uses `chilli-cli` |
| [Watcher skill](chilli-manager-skill.md) | How one session steers others |

## Contributing

| Document | What it covers |
|---|---|
| [Contributing](../CONTRIBUTING.md) | Build, test, pull requests |
| [Architecture](ARCHITECTURE.md) | How the parts fit together |
| [Building on a Mac](MAC.md) | Tools, scripts and what differs from Windows |
| [Engineering](ENGINEERING.md) | The details behind the rules for code in this project |
| [Package managers](PACKAGING.md) | For the maintainer: bring a release to Homebrew and winget |
| [Interface rules](UI-RULES.md) | Words, spacing, colours, keyboard, widths |
| [Viewer header](VIEWER-HEADER-MATRIX.txt) | Which button shows for which kind of file |
| [Brand](BRANDING.md) | Logo files, sizes and colours |

## Security and protocols

| Document | What it covers |
|---|---|
| [Security](../SECURITY.md) | Reporting a problem, the model, known limits |
| [Safety rules](SAFETY-RULES.md) | Rules for code that lets an agent or a phone do something |
| [Window control](UI-AGENT-API.txt) | The protocol behind `chilli-cli ui` |
| [Preview access for agents](BROWSER-AGENT-API.txt) | The protocol behind the preview |
| [Preview design](BROWSER-DESIGN.txt) | How the preview is kept apart, and its open risks |
| [Phone access design](PHONE-ANYWHERE-DESIGN.txt) | How a phone connects |
| [Phone access security](REMOTE-SECURITY.txt) | Controls and open risks |
| [Machines](MACHINES-DESIGN.txt) | Terminals and files on other computers over SSH |

What changed in each version: [changelog](../CHANGELOG.md).
