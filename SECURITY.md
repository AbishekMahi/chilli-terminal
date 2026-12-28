# Security

## Report a problem

Please do not open a public issue for a security problem. Use the repository's **Security** tab, then **Report a vulnerability**. Say what you found, how to reproduce it and what an attacker could do with it.

Only the latest release gets fixes.

## What Chilli protects

Chilli runs your shells and agents with the rights of your user account. **It is not a sandbox.** Within that:

- **Local pipes.** The window, the background part and `chilli-cli` talk over pipes that only your user account can open. The window and `chilli-cli` check that the other side is Chilli.
- **The page.** The interface consists of local files. It cannot open other pages or load scripts from the internet. Text from Markdown files and agents is cleaned before it is shown.
- **Files.** Clicking a path never runs a program. Scripts open as text. Network and device paths that appear in terminal output are ignored, so output cannot make Chilli contact another computer.
- **Git.** Chilli runs git only in repositories you allowed with a click, and only to read. Hooks, filters, outside programs and network access of the repository are switched off for these runs.
- **Pasting.** Several lines going to a program that would run each one are shown first. Control characters are removed.
- **Agents.** Each part of agent access has its own switch and a visible sign in the status bar. Seeing and arranging the window, reading and typing are on from the start. Answering permission questions is off.
- **Phone access.** Off until you start it, encrypted between phone and computer, with a one-time code and a password. A new phone can only look. See [docs/REMOTE-SECURITY.txt](docs/REMOTE-SECURITY.txt).
- **Updates.** They come only from this project's GitHub releases, and the setup file (Mac: the zip of the app) must match the checksum of its release. On a Mac the unpacked app must also be Chilli, of the chosen version, with a whole signature, and it takes the old one's place in one step. A version downloaded ahead of time waits in your own Chilli folder and is checked again right before it is installed.

Contributors: read [docs/SAFETY-RULES.md](docs/SAFETY-RULES.md) before changing any of these.

## Known limits

- **Programs that run as you** can do whatever you can do. They can read Chilli's files and use its pipes while agent access is on.
- **Agents can read other sessions** while that switch is on. Known forms of keys and passwords are masked, others are not.
- **Files.** The explorer, viewer and search can open every local file your account can read.
- **Shared computers.** Another user of the same Windows computer could create a pipe with Chilli's name before Chilli starts. The window refuses a background part that is not Chilli or that belongs to another user, but the pipe that `chilli.cmd` uses to open sessions is not checked in this way.
- **Git.** A flaw in git itself could still be reached in a folder you allowed. Do not allow folders you do not trust.
- **Phone page.** Whoever delivers it, Cloudflare or your own server, could in theory change it.
- **Checksums** come from the same place as the download. They find damaged files, not a compromised GitHub account.
- **Releases are not signed** with a paid certificate.
- **Mac sessions and updates.** The background part runs from a copy of the app in Chilli's data folder. Another program that runs as you could put a program of its own there and receive what you type. If you move the app while sessions run, the background part also accepts a Chilli Terminal in `/Applications` or `~/Applications`, and nothing but the path says that it is Chilli.
