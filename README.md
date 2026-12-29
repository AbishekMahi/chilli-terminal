<div align="center">

<img src="assets/branding/github/readme-header.png" alt="Chilli Terminal" width="100%">

[![Release](https://img.shields.io/github/v/release/AbishekMahi/chilli-terminal?label=release)](https://github.com/AbishekMahi/chilli-terminal/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/AbishekMahi/chilli-terminal/total?label=downloads)](https://github.com/AbishekMahi/chilli-terminal/releases)
[![License: MIT](https://img.shields.io/github/license/AbishekMahi/chilli-terminal)](LICENSE)

[Download](#download) · [Why Chilli](#why-chilli) · [Quick start](#quick-start) · [Features](#features) · [Questions](#questions) · [Documentation](docs/README.md) · [Changelog](CHANGELOG.md)

[![Download for Windows](https://img.shields.io/badge/Download-Windows-E8590C?style=for-the-badge)](https://github.com/AbishekMahi/chilli-terminal/releases/latest/download/Chilli-Windows-Setup.exe)
[![Download for Mac](https://img.shields.io/badge/Download-Mac-E8590C?style=for-the-badge)](https://github.com/AbishekMahi/chilli-terminal/releases/latest/download/Chilli-Mac.zip)

</div>

Chilli is a free, open-source terminal for Windows and Mac, made for running several Claude Code sessions and other AI coding agents at once. It keeps every session running when you close the window, and shows which one is working, which one has finished and which one waits for your answer.

![Chilli on a Mac: four sessions in a list, one waiting for an answer and one working, beside the file explorer and a Claude Code session over a picture of space](docs/screenshots/mac-main.jpg)

## What it is for

With one coding agent, any terminal will do. With four, you keep switching between windows to find the one that stopped to ask something.

- **Run multiple Claude Code sessions side by side.** All sessions are in one list, in groups you name, or next to each other in split panes.
- **Know which agent is waiting for an answer.** "Needs you" lists every session with an open question. For Claude Code you can answer right there.
- **Keep terminal sessions running after closing the window.** Shells and agents run in the background and are back when you open Chilli again.
- **Check your sessions from your phone.** Read along, and answer if you allow it, in the phone's browser.
- **Use a local LLM, also without an agent.** Download a model in Chilli and chat with it, or start Claude Code or OpenCode with it. Ollama, LM Studio and llama.cpp work too.
- **See what changed.** Files, git history and who changed each line are beside the terminal.

## Why Chilli

| | |
|---|---|
| **Close the window, keep the work** | Sessions run in the background. Closing the window or installing an update does not end them. |
| **One list of what needs you** | Every open question, usage limit and error of all sessions, with a desktop message when Chilli is in the background. |
| **The real terminal of your agent** | Claude Code, Codex and OpenCode run as they are, with their own screen and commands. No chat window is put in front of them. |
| **A browser beside the session** | Click a part of your page, write your question, and the agent gets the element and a picture. If you allow it, the agent can test the page itself. |
| **It feels like a chat** | Text starts at the bottom and grows upwards, so your input stays in one place. One setting brings back the classic way. |
| **It looks the way you like** | Nine moods change colours, text and background in one click. Or ask Claude: "make Chilli feel like a rainy evening". |
| **Notes beside your sessions** | Sticky notes that save themselves, in groups, with earlier versions. Tell Claude "add a note" and it is there. |
| **Keys that agents use but do not see** | Save an API key once. Agents use it by its name, and Chilli asks you first. |
| **Your phone as a second screen** | Read, answer and send photos from the phone's browser. No app and no Chilli account. |
| **The same on Windows and Mac** | One program with the same features. The few things macOS does not allow are [listed](docs/BROWSER.md). |
| **You decide what agents may do** | A switch for each part of agent access, and a sign in the status bar. Answering permission questions is off. |
| **Work and personal, side by side** | Click + and "Claude with another account…", type a name, sign in once. Both accounts run at the same time and stay signed in. Codex works too. |
| **All your git projects at once** | Open a folder with several projects inside. Each shows its branch and changes, even when the main folder has no git. |
| **Your conversations stay** | Claude Code deletes conversations after 30 days. In the sessions Chilli starts, it keeps them for a year. |
| **Private and free** | No account, no analytics, no tracking. Open source under the MIT license. |

## Download

Choose your system. The links always give you the newest version.

| System | File | How |
|---|---|---|
| Windows 10 or 11 | **[Chilli for Windows](https://github.com/AbishekMahi/chilli-terminal/releases/latest/download/Chilli-Windows-Setup.exe)** | Open it and click Install. No administrator rights needed. |
| Windows, without installing | [Zip file](https://github.com/AbishekMahi/chilli-terminal/releases/latest/download/Chilli-Windows-portable.zip) | Unpack it into a folder you keep, then open `Chilli.exe`. |
| Mac with Apple silicon, macOS 13.3 or later | **[Chilli for Mac](https://github.com/AbishekMahi/chilli-terminal/releases/latest/download/Chilli-Mac.zip)** | Unpack it and move Chilli Terminal into Applications. |
| Mac, with [Homebrew](https://brew.sh) | `brew install --cask abishekmahi/tap/chilli-terminal` | Paste it into any terminal. |

Every version, with its notes and checksums, is on the [releases page](https://github.com/AbishekMahi/chilli-terminal/releases).

The files are not signed with a paid certificate, so Windows and macOS warn you the first time. [INSTALL.md](INSTALL.md) explains what you see, how to check the download, and how to update or remove Chilli.

Chilli is used on Windows 11 and on Apple silicon. Windows 10 (version 1809 or later) should work but has not been tested. There is no version for Linux or Intel Macs.

Chilli does not contain a coding agent. Install the one you use and sign in to it as usual. If it is missing, the start page shows its maker's install command.

## Quick start

1. Open Chilli. On the start page choose a folder, then Claude Code, Codex, OpenCode, another command or a plain shell.
2. Press <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>L</kbd> for another Claude Code session, or <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>D</kbd> to split the view to the right.
3. When a session asks something, "Needs you" in the title bar counts it. <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>J</kbd> takes you there.
4. Close the window when you like. Your sessions go on. To end them all, run "Quit and end all sessions" from the command palette.

Press <kbd>F1</kbd> for help on every feature. The hands-on tour there takes you through the basics.

## Features

The full list, with every shortcut and setting, is in [docs/FEATURES.md](docs/FEATURES.md).

**Sessions**

- Sessions survive closing the window. They end when you quit Chilli completely or restart the computer.
- Split panes, groups, saved workspaces, layouts, and launchers for the folders and agents you use often.
- "Needs you" shows open questions, usage limits and errors of all sessions in one list.
- A task queue sends the next task when a session is idle, and never into an open question.
- The computer stays awake while an agent works; if you want, also the screen, and with the lid closed.
- Each session has its own files, pictures, activity and browser tabs. They change with the session.
- *Home*, a click on the logo: open sessions with their state, recent folders, and a start for new ones.
- *Quick notes*: sticky notes in groups, with a pin, a bin and earlier versions.
- "Open with Chilli" on a folder, in File Explorer and in Finder.
- Pasting several lines into a shell shows them first, so nothing runs by surprise.
- Terminals and files on your own servers, over SSH.

**Look and feel**

- *Moods*: colours, text and a background together, in one click. Undo takes it back.
- Nine backgrounds that Chilli draws itself, or a picture of your own, faded until text stays readable.
- Text grows from the bottom, as in a chat, or from the top, as in a classic terminal.
- The *Style* page shows every choice at once in a sample terminal: looks, themes, accent, font and cursor. Undo goes back step by step.
- Prompt styles with folder, git branch and the result of the last command, without editing your shell's files. New in PowerShell on Windows and not yet checked there by hand.
- A light and a dark theme that follow the system, and a look of its own for a folder or launcher.
- A search field in Settings finds every choice.
- On a Mac, Chilli can be the default terminal.
- The memory panel shows this computer's processor, memory, disks and battery; `chilli-cli info` prints them as a card.

**Claude Code and other agents**

- Claude Code, Codex and OpenCode show as working, needs you or finished. Other programs can be [added in the settings file](docs/AGENTS.md).
- *Activity* shows the builds, tests and other commands of a session with their live output.
- *Files* lists what the session edited, with added and removed lines, and its pictures.
- Agents can suggest a launcher or a watcher, change the look and add notes. What protects you is changed only by you.
- *API keys*: 28 services are ready to choose, or import a `.env` file. Ask Claude to set one up: it fills in the rest, and you paste the key.
- The status bar shows how full the context window is and how much of your plan is used. This needs Node.js. For Codex it shows the 5-hour and weekly limits.
- *Continue after the usage limit*: if you switch it on for a session, Chilli sends your text once the limit is over, after checking the screen.
- *Copy clean* takes text out of an agent without its indent and trailing spaces, or as one paragraph.
- If you ask it to, Claude Code can arrange the window and work with other sessions through [`chilli-cli`](docs/CLI.md). Each part has a switch under *Agent access*. Answering permission questions is off.

Claude Code has the deepest support. The support for Codex and OpenCode was built from their public source and has not been checked with the live programs yet.

**Local models and chat**

- Find a model on Hugging Face while you type. Chilli shows its size and if it runs well on your computer, and needs no other program.
- *Chat with a local model*: for questions that need no agent. It runs on your computer, reads only what you write or attach, and runs no commands.
- *Web search* for each chat, off by default. It works without a key, about 100 searches a day, or with your own Tavily, Brave Search or SearXNG.
- Start Claude Code or OpenCode with a local model, and switch the model while the session runs. Codex works with Ollama and LM Studio.
- Any OpenAI-compatible service with your own key, such as OpenRouter, if a model on your computer is not enough.

[docs/LOCAL-MODELS.md](docs/LOCAL-MODELS.md) explains the setup and the limits.

**Files and git**

- File explorer, search, a viewer for Markdown, code, pictures, PDF and tables, and a small editor.
- *Ask about lines*: choose lines of a change, write a question, and the agent of that folder gets them with the file and line numbers.
- A folder with several git projects shows each one with its branch and changes.
- Pictures as in a gallery: next, zoom and full view.
- Git view: changed files, history with a commit graph, the differences of each commit, the history of one file, and who changed each line. It only reads and runs only in folders you allowed.

**A browser beside every session**

- Your localhost site and any website, in tabs that come back when you open Chilli again.
- *Pick and ask*: click a part of the page and write your question. The session gets it with the element and a picture.
- Phone, tablet and desktop sizes, incognito tabs, and staying signed in if you switch it on.
- When you allow it, agents can click, type, fill forms, take pictures, read errors and save a PDF with `chilli-cli preview`.
- A website cannot reach this computer or your network, and agents see it only if you allow it.

[docs/BROWSER.md](docs/BROWSER.md) explains it, with what works differently on a Mac.

**Phone access**

- Read the whole session as a chat, send messages, photos and files, and answer permission questions with Yes or No.
- Type commands into your plain shells, if you switch it on.
- Choose how to connect: a free Cloudflare address without an account, Tailscale for your own devices only, a public Tailscale address that stays, or your own tunnel or server.
- Off until you start it, and it switches itself off again.
- Paired with a one-time code and a password, encrypted between phone and computer. A new phone can only look.

[docs/REMOTE.md](docs/REMOTE.md) explains the setup, [docs/REMOTE-SECURITY.txt](docs/REMOTE-SECURITY.txt) the protection and its limits.

![The nine moods of Chilli: deep space, northern lights, neon sunset, city at night, moonlit sea, misty mountains, rainy evening, by the fire and soft morning](docs/screenshots/mac-moods.jpg)

The nine moods. Each is one click in Settings > Appearance.

| | |
|---|---|
| <img src="docs/screenshots/mac-needs-you.jpg" alt="The list Needs you with a question of Claude Code, its exact command and the buttons Yes and No" width="440"><br>Needs you: read the exact command and answer with one click | <img src="docs/screenshots/mac-split.jpg" alt="A Claude Code session and a shell with the two-line prompt side by side, over a background picture" width="440"><br>Split panes, a background picture and the two-line prompt |
| <img src="docs/screenshots/mac-style.jpg" alt="The Appearance page of the settings with a sample terminal and ready-made looks" width="440"><br>Appearance: ready-made looks with a live sample | <img src="docs/screenshots/mac-info.jpg" alt="A pepper drawn in the terminal beside the system, processor, memory, disk and battery of the computer" width="440"><br>`chilli-cli info` |
| <img src="docs/screenshots/phone-chat.png" alt="A Claude Code session as a chat on a phone" width="240"><br>A session on the phone | <img src="docs/screenshots/phone-question.png" alt="A permission question on a phone with the buttons Yes and No" width="240"><br>A question on the phone |

![Chilli on Windows: five sessions in a list, the file explorer, and a Claude Code session beside PowerShell](docs/screenshots/windows-split.jpg)

Chilli on Windows, with Claude Code beside PowerShell.

<sub>The other pictures are from a Mac. The projects in all of them are made up.</sub>

## Shortcuts

| Action | Windows | Mac |
|---|---|---|
| New shell | `Ctrl+Shift+T` | `Cmd+T` |
| Quick notes | `Ctrl+N` | `Cmd+N` |
| New Claude Code session | `Ctrl+Shift+L` | `Cmd+Shift+L` |
| Next session that needs you | `Ctrl+Shift+J` | `Cmd+Shift+J` |
| "Needs you" list | `Ctrl+Shift+Y` | `Cmd+Shift+Y` |
| Split right / down | `Ctrl+Shift+D` / `Ctrl+Shift+O` | `Cmd+D` / `Cmd+Shift+D` |
| Command palette | `Ctrl+Shift+P` | `Cmd+Shift+P` |
| Open a file by name | `Ctrl+P` | `Cmd+P` |
| Find in the terminal | `Ctrl+Shift+F` | `Cmd+F` |
| File explorer | `Ctrl+Shift+E` | `Cmd+Shift+E` |
| Activity | `Ctrl+Shift+A` | `Cmd+Shift+A` |
| Browser preview | `Ctrl+Shift+U` | `Cmd+Shift+U` |
| Close session or pane | `Ctrl+Shift+W` | `Cmd+W` |
| Help | `F1` | `Cmd+?` |

You can change them under `keys` in `config.json`. Settings > Shortcuts shows all of them.

## Updates

When a new version is out, Chilli downloads and checks it in the background and shows **Restart to update** in the status bar. One click installs it, and your sessions keep running, on Windows and on a Mac.

After some updates **Finish update** appears in the status bar: the part in the background that runs your sessions is still the older version. Restarting that part **ends the open sessions**. Chilli names them and asks first. They open again in the same folders and Claude Code continues its conversation, but anything that was running stops. You can also wait: it happens by itself once all sessions are closed.

Chilli never restarts while you work without asking. **Settings > Updates** lists all versions, newer and older, with their notes and download counts, and has the switch to turn the download off.

## Privacy

No account, no analytics, no tracking. Chilli itself uses the network only for this:

| When | What |
|---|---|
| Once a day, and when you open Settings > Updates | Asks GitHub for the list of versions. If a newer one is out, it is downloaded and checked, unless you switch that off or the connection is metered. The daily check can be switched off too. |
| You install an update | Downloads it from this project's GitHub releases if it is not here yet, and compares its checksum with the one on GitHub. |
| You start phone access | Connects through Cloudflare, Tailscale or your own server, as you chose. For the free address it first asks, then downloads Cloudflare's helper program from GitHub. |
| You search for or download a local model | Asks Hugging Face, and downloads the model from there. The program that runs it comes from GitHub, once, after you agree. |
| You switch on web search in a chat | Your question and a few words from the chat go to the search you chose, never its files. Chilli then opens up to 3 of the pages found. The free search asks You.com first, and if there is no answer also Exa, then Wikipedia. The rest of the chat stays here. |
| You connect the chat to an online service | Your messages in that chat go to that service. A line below the message says where. |
| You or an agent use a saved API key | Connects to the service of that key. Chilli asks you first, unless you allowed that key for the project. |
| You add a machine | Connects to that computer with SSH. |
| You use the preview | Loads the page you open and, like any browser, the files it takes from other sites. Settings > Preview can block those for local pages. Words typed into the address box are searched with Google. |

On Windows the interface uses Microsoft's WebView2, which may contact Microsoft by itself. If you dictate on the phone, the phone's browser turns speech into text, usually through Apple or Google. Your agents and commands connect wherever they normally do.

To show activity, files and usage, Chilli reads Claude Code's session files on your computer. They go nowhere except to a phone you paired. In the sessions it starts, Chilli sets its own Claude Code status line, so your own does not show there.

## Questions

**How do I run several Claude Code sessions at the same time?**
Open one session per task with <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>L</kbd>. They appear in the list on the left with their state. Agents that change the same repository get in each other's way, so give each one its own folder, for example a git worktree.

**Do my sessions keep running when I close the terminal window?**
Yes. They run in a background program, and you find them again with their output when you open Chilli. They do not survive a restart of the computer. Chilli then opens them again in the same folders, and Claude Code and Codex continue their conversations.

**How do I see which agent is waiting for me?**
Its dot turns red, "Needs you" in the title bar counts it, and a desktop message appears if Chilli is in the background.

**Is this only for Claude Code?**
No. It is a normal terminal for PowerShell, cmd, bash, zsh and any other command. Some features, such as answering from the list, the activity view and exact usage numbers, work with Claude Code only.

**Can I use it on my phone?**
You can open your sessions in the phone's browser while your computer is on and phone access is started. There is no phone app, and no alerts arrive while the page is closed.

**Can an agent do things in Chilli by itself?**
Agents can see and arrange the window, and read and type into other sessions. These parts are on from the start, and you can switch each of them off under *Agent access* in the status bar. Permission questions stay with you, unless you start a watcher and set its rules.

**Is it safe to run agents in it?**
Chilli is not a sandbox. Shells and agents have the same rights as your user account, as in any terminal. [SECURITY.md](SECURITY.md) describes what Chilli protects and what it does not.

**How do I use two Claude accounts?**
Click **+**, choose **Claude with another account…**, type a name such as `work` and sign in once. From then on it is in the + menu. Your usual account stays signed in, and there are no folders, aliases or shell settings to edit. For Codex: **Settings > Launchers > Use another account**.

**Can Claude set up Chilli for me?**
Yes. Ask it to change a setting, make a launcher or prepare a watcher. It shows a launcher or watcher to you first, and nothing is added or started until you click. What protects you, such as what agents may do, only you can change; it tells you the steps.

**Can I run a coding agent with a local model, without a cloud account?**
Yes. Choose *Local model* under **+**, download a model in Chilli, and start OpenCode or Claude Code with it. A model from Ollama, LM Studio or llama.cpp works too; Codex works with the first two. The model must be able to use tools and needs a large context, 64k tokens or more is best. Anthropic does not support Claude Code with other models.

**Can I just chat with a local model, without an agent?**
Yes. Choose **+ > Chat with a local model**. It answers any question, and your text stays on this computer unless you switch on web search or connect an online service.

**Can Claude see my API keys?**
Not when it uses them by name with `chilli-cli keys`: Chilli sends the request itself and asks you first. A program that is started with a key can read it, so allow that only for programs you trust. [docs/CLI.md](docs/CLI.md#api-keys) has the details.

**Does it cost anything?**
No. The agents you use may have their own prices.

**How much memory does it need?**
More than a plain native terminal, because the interface runs in a web view. The memory panel in the status bar shows what Chilli and each session use, and the processor, memory, disks and battery of this computer. `chilli-cli system` and `chilli-cli info` show the same in a terminal.

## Build from source

**Windows:** needs the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and the WebView2 Runtime, which is part of Windows 11.

```powershell
git clone https://github.com/AbishekMahi/chilli-terminal.git
cd chilli-terminal
dotnet build app\Chilli.csproj -c Release -o bin
bin\Chilli.exe
```

**Mac:** needs Xcode and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). See [docs/MAC.md](docs/MAC.md).

```sh
git clone https://github.com/AbishekMahi/chilli-terminal.git
cd chilli-terminal
dotnet workload install macos
scripts/install-mac.sh
```

| Folder | Contents |
|---|---|
| `app/` | C# program: window, session host, phone server |
| `app-mac/` | Mac window and terminal, built on the shared code in `app/` |
| `web/` | Interface in plain HTML, CSS and JavaScript, no build step |
| `tools/` | `chilli-cli` and the Windows installer |
| `tests/` | Page tests in Node.js and C# tests |

[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) explains how the parts fit together.

## Contributing

Bug reports, ideas and pull requests are welcome. Start with [CONTRIBUTING.md](CONTRIBUTING.md). For security problems, please follow [SECURITY.md](SECURITY.md) instead of opening an issue.

## License

[MIT](LICENSE). Parts made by others are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Chilli is an independent project. It is not affiliated with Anthropic, OpenAI or the makers of any other agent named here. Claude and Claude Code are trademarks of Anthropic. Codex is a trademark of OpenAI.
