# Chilli Terminal features

Every feature of Chilli 1.9.0 (Chilli Terminal): what it is, how to use it, its shortcut and its setting.
This file is generated from `web/help-data.js`, the same data as the in-app help (press `F1` or the `?` button in the title bar).
Do not edit it by hand: change `web/help-data.js`, then run `node scripts/gen-features.js`. `node tests/test-help.js` fails when a feature in the code has no entry.

143 features in 11 groups. Shortcuts are the defaults; every one can be changed under `keys` in `%APPDATA%\Chilli\config.json`. Features marked *(config / command line only)* have no button.

## Contents

- [Sessions](#sessions) (33)
- [Claude](#claude) (14)
- [Files & editor](#files--editor) (25)
- [Splits](#splits) (8)
- [Tab strip & layout](#tab-strip--layout) (7)
- [Search & palette](#search--palette) (5)
- [Terminal](#terminal) (22)
- [Safety & privacy](#safety--privacy) (13)
- [Settings](#settings) (6)
- [Shortcuts](#shortcuts) (2)
- [Troubleshooting & rollback](#troubleshooting--rollback) (8)
- [All shortcuts](#all-shortcuts)
- [What's new](#whats-new)
- [Naming](#naming)

## Sessions

### Sessions that survive closing the window

Every shell runs in a small background session host, so closing the Chilli window does not end your work.

How to use:

1. Close the window with the x in the title bar: your sessions keep running, until you restart or shut down the PC.
2. Start Chilli again: every session comes back with its history.
3. To really end everything, use the palette entry "Quit and end all sessions".

**Where:** Title bar x; palette  
**Palette:** *Quit and end all sessions*  
**Help link:** `help:persistent-sessions`

### Home

See your open sessions, those that need you first, and start a new one in a folder. It opens by itself when Chilli starts with no session.

How to use:

1. Click the Chilli logo at the top left to open Home; click it again or press Esc to go back.
2. Click a session to go to it.
3. Choose a folder, then click what you want to start. Agents found on this PC say "Ready".
4. Recent folders start again with one click, with the agent you used there.
5. The box at the bottom of the page turns it off ("startPage": false in config.json): Chilli then starts with a plain shell.

**Where:** Chilli logo; + > Choose folder and agent…; palette "Home"  
**Setting:** `startPage`  
**Palette:** *Home*  
**Help link:** `help:start-page`

### Local models

Start an agent with a model that runs on this computer: a built-in one that Chilli runs for you, or one from Ollama, LM Studio or llama.cpp.

How to use:

1. + > Local model… > Models…: search Hugging Face, paste a link, or add a .gguf file or a folder you have. Chilli finds the models that are on this computer already; Search this computer looks in every folder. Chilli says before the download whether a model fits this computer.
2. Find a model searches while you type and shows the size of the best file for this computer and if it runs well here, is a tight fit, or is too big.
3. Models you already have are listed by themselves: from the folder models in your home folder, LM Studio, Hugging Face, llama.cpp, Jan and GPT4All. They stay where they are. Models of Ollama are listed while Ollama runs.
4. The engine for built-in models (llama.cpp) is downloaded once, on first use. It stops when nothing used it for 15 to 30 minutes and starts again by itself.
5. Switch the model: click its name in the status bar. The session and its conversation stay; the new model reads the conversation again, so the first answer takes longer.
6. One built-in model is loaded at a time, so a switch changes all sessions that use one. After 10 minutes without work it gives its memory back.
7. Built-in models work with Claude Code and OpenCode. A Mac needs an Apple chip for them.
8. + > Local model…, choose a folder, a model and an agent, then Start.
9. The model must be able to use tools and hold at least 25k tokens of text, better 64k.
10. If the model program does not answer after a restart, nothing is started and nothing goes to a cloud model.

**Where:** + > Local model…; palette "New session with a local model" and "Models: download, add or remove"  
**Palette:** *New session with a local model*, *Models: download, add or remove*  
**Help link:** `help:local-model`

### Chat with a local model

Ask a built-in model something without an agent. It is quicker than an agent, and nothing leaves this computer unless you write a link, turn on web search or choose your own service.

How to use:

1. + > Chat with a local model. Enter sends, Shift+Enter makes a new line, and the stop button ends an answer.
2. Click the model's name at the top to switch it. The chat stays. One built-in model is loaded at a time, so sessions with a local model change too.
3. Open chats have their own cards below your sessions, also after a restart. The x or Ctrl+W closes a card; the chat stays in your chats.
4. The gear has the settings of this chat: thinking on, short or off, longest answer, creativity and your own instructions. More has Top P, Top K, Min P, the penalties, seed, stop words and answers in JSON. The context size is the same for all chats. Sentences about instructions are taken out of the thoughts you see.
5. Save settings as a preset to use them again, or click Use for new chats.
6. The pencil below a question changes it and asks again. An earlier question goes on in a copy of the chat.
7. Use the open page, under the paper clip, attaches the text of the page you have open in the browser of Chilli, also where you signed in, such as X or LinkedIn. It happens only when you click it, and what you typed into the page stays out.
8. The paper clip attaches files, or drop them on the page: PDF, Word, Excel, PowerPoint, OpenDocument, EPUB, RTF, CSV, code and other text. Chilli reads them on this computer. Up to 8 files with 200,000 characters together; of a longer one the model gets the start. A PDF that is only pictures of pages has no text to read.
9. Write a link, and the model reads the page: articles, documentation, PDF files, and public posts on X, Reddit, YouTube, Instagram, Facebook, Bluesky and Mastodon. Up to 3 links in a question; the x beside "Opens …" leaves one out. Chilli opens the page itself. If it cannot read it, Jina AI (r.jina.ai) gets the address, never your question; addresses that look secret are not given to it. For a page that needs a login, open it in the browser of Chilli and choose Use the open page under the paper clip.
10. Search looks in titles and messages. At the end of the settings you can save a chat as text or as a file; Import a chat… below the list opens such a file. The button left of the chat's name hides and shows the list.
11. Below the message field you see how much of the context is used, as of the last answer. Click it to change the size. Compact beside it lets the model write a summary of the older messages and read that instead; you still see the whole chat.
12. A smaller context size needs less memory. While sessions use the model, a change waits until they are closed.
13. The model sees only what you write or attach, and runs no commands. For work in a folder, start a session with an agent.
14. Chats are saved on this computer, up to 500. Point at one in the list to rename or delete it.
15. When a chat gets longer than the model can hold, the oldest messages are left out. A line shows from where on the model still reads.
16. Ollama, LM Studio and services on the internet work as your own service. For the phone, see Local chats on the phone.

**Where:** + > Chat with a local model; Home; palette "Chat with a local model"  
**Palette:** *Chat with a local model*  
**Help link:** `help:local-chat`

### Web search and your own service in the chat

Let the chat search the web, or chat with a model of a service you have a key for. A line below the message says where your text goes.

How to use:

1. The globe beside the message turns web search on for this chat; it is off in new chats until you choose Start new chats with web search on in the form of the search. Your question and a few words from the chat go to the search service, never its files.
2. For a later question such as “and how much is it?” the model writes the search words itself, from what was said before. Chilli then opens up to 3 of the pages found and gives their best parts to the model. The words that were searched for and the pages stand below the answer.
3. The first click on the globe offers the free search, without a key: your question goes to You.com first, and if there is no answer also to Exa, then to Wikipedia. You can also use a key of Tavily or Brave Search, or your own SearXNG, which needs json in its search formats.
4. Your own service: click the model's name > Add your own service, then enter its address, your key and the model names. Any OpenAI-compatible address works, such as OpenRouter, or Ollama at http://localhost:11434.
5. With a service on the internet the whole chat with its files goes there, also what you wrote before to a local model. No local model has to be installed or loaded.
6. The model you choose counts for this chat and for new ones. Other chats keep theirs.
7. Keys are kept sealed for your user account and go only to the address they were saved for. An address without https works only on this computer and in your own network.
8. Thinking, context size, Top K, Min P and the repeat penalty are for local models. A setting that the service does not know is left out.
9. Web pages can hold wrong or hostile text. The model can only write text in the chat: it cannot open links itself, and runs no command. Check the sources.

**Where:** Chat: the globe, the model's name, or the gear > Your own services  
**Help link:** `help:chat-services`

### When an agent is not installed

Instead of an error you see the maker's own install command, with Copy and Try again.

How to use:

1. "Open a shell with this command" types it for you. It runs only when you press Enter.
2. When the installer has finished, press "Try again". Other sessions keep running, and Chilli does not have to be restarted.
3. Agents installed with npm also start on a Windows that blocks scripts; your Windows settings are not changed.
4. "Start it anyway" is for a command that your own PowerShell profile defines.

**Where:** In the new session  
**Help link:** `help:agent-not-installed`

### New Claude session

Starts Claude Code in a new session, in the folder of the current session.

How to use:

1. Press the shortcut, or click + (sessions panel, tab strip or status bar) and pick New Claude session.
2. The command that is started comes from "claude.command" and "claude.args" in config.json.

**Where:** + menu; palette "New Claude session"  
**Shortcut:** `Ctrl+Shift+L`  
**Setting:** `claude.command`, `claude.args`  
**Palette:** *New Claude session*  
**Help link:** `help:new-claude`

### New shell

Opens a new shell in the folder of the current session.

How to use:

1. Press the shortcut, or + > New shell.
2. Which shell starts: "shell" in config.json. "auto" (default) uses PowerShell 7 when installed, otherwise Windows PowerShell. Any program path works (cmd.exe, bash.exe, wsl.exe).
3. A session with no folder starts in "startDir" (default ~, your home folder).

**Where:** + menu; palette "New shell"  
**Shortcut:** `Ctrl+Shift+T`  
**Setting:** `shell`, `startDir`  
**Palette:** *New shell*  
**Help link:** `help:new-shell`

### Machines: your servers and laptops

Terminals and files on your own other computers, through the SSH program that comes with Windows. No account, nobody in between.

How to use:

1. + menu > Machines (or Settings > Machines) > Add machine. Type its address and your user there, or pick one from your own ssh settings. The other machine needs an SSH server (most Linux servers have one).
2. Chilli makes a separate key with a passphrase and shows one line to paste on the other machine. The first time, compare the fingerprint. If it ever changes, Chilli stops and says so.
3. Terminal opens a session there. With tmux on that machine your work survives a lost connection and closing the session here; without it, what runs there ends. Chilli says which one it is.
4. Files opens the machine in the file explorer: open, edit, save, upload, download. A file that changed meanwhile is never overwritten by a save without asking.
5. "Only folders I pick" uses a separate user that the other machine itself locks into those folders (Linux; Chilli shows the setup lines). A normal login always reaches everything its user can.
6. Lock forgets the passphrase. Remove deletes Chilli's key and shows the line to take out on the other side. AI agents, watchers and the phone page cannot see or use machines.

**Where:** + menu; palette "Machines…"; Settings > Machines  
**Palette:** *Machines…*, *Machine: terminal on **, *Machine: files on **  
**Help link:** `help:machines`

### Close a session

Ends the session and the program running in it. Chilli asks first.

How to use:

1. Press the shortcut, or hover a session and click x, or middle-click it, or right-click > Close session.
2. "Don't ask me again" in that dialog turns the question off (see Troubleshooting to turn it back on).
3. When a program ends by itself with exit code 0 the session closes ("closeOnExit"); otherwise it waits for a key.

**Where:** Session card x; card menu; palette  
**Shortcut:** `Ctrl+Shift+W`  
**Setting:** `closeOnExit`  
**Palette:** *Close session*  
**Help link:** `help:close-session`

### Switch between sessions

Move to the next or previous session, or pick one from the list or the palette.

How to use:

1. Ctrl+Tab and Ctrl+Shift+Tab cycle through sessions.
2. Click a session in the sessions panel or tab strip.
3. Type a session name in the palette: every open session is listed there.

**Where:** Sessions panel; palette  
**Shortcut:** `Ctrl+Tab`, `Ctrl+Shift+Tab`  
**Palette:** *<session title> — <folder>*  
**Help link:** `help:switch-sessions`

### Needs you: one list of sessions that wait for you

The "Needs you" button in the title bar counts the sessions that ask something, hit a usage limit or stopped with an error. Click it to see them all, and answer without looking for the session.

How to use:

1. Click "Needs you" in the title bar, or press the shortcut. The one waiting longest is on top; finished sessions are at the bottom.
2. For Claude Code you see the exact command and the same choices Claude offers. Your click answers that one question. Chilli looks at the screen again first: if the question changed, nothing is sent.
3. A long command must be scrolled to its end before you can say yes.
4. "Open session" goes to the session. It is the only button when Chilli cannot read the whole question (passwords, trust questions, cut-off commands, other agents).
5. "Desktop pop-ups" turns the Windows messages on or off; "Send a test notification" shows one, so you know they work.
6. Only a real click answers. The command line and scripts cannot.

**Where:** Title bar  
**Shortcut:** `Ctrl+Shift+Y`  
**Palette:** *Needs you: sessions waiting for you*  
**Help link:** `help:needs-you`

### Codex, OpenCode and other agents

Chilli shows working, needs you and finished for Claude Code, Codex and OpenCode, and makes a fair guess for other programs.

How to use:

1. Nothing to set up, and Chilli never changes an agent's own settings. It reads the status the agent sends to the terminal, its title, or the last lines on the screen.
2. To add an agent, put an entry under "agents" in config.json: id, name, process (its .exe names), title and screen patterns. See docs/AGENTS.md.
3. Agents you add are listed with "Open session" only: answer buttons need a check that is built in for Claude Code.

**Where:** config.json  
**Setting:** `agents`  
**Help link:** `help:other-agents`

### Jump to the session that needs you

Goes to the next session that is waiting for an approval or an answer (red pulsing dot).

How to use:

1. Press the shortcut. In a split view it focuses that pane.
2. If nothing is waiting, Chilli says so.

**Where:** Palette  
**Shortcut:** `Ctrl+Shift+J`  
**Palette:** *Go to the next session that needs you*  
**Help link:** `help:next-asking`

### Rename a session

Give a session your own name. Claude sessions otherwise follow Claude's own session title.

How to use:

1. Double-click the session (or right-click > Rename), type, press Enter. Esc cancels; clicking elsewhere keeps what you typed. The name stays after a restart.
2. In a Claude session Claude gets the same name (/rename) as soon as it waits with an empty input. If you use /rename in Claude later, the tab follows.
3. Right-click > "Reset to Claude's session name" goes back to the automatic name.

**Where:** Session card; card menu; palette  
**Palette:** *Rename session*  
**Help link:** `help:rename`

### Session status dots

A dot on each session: yellow pulsing = working, green = finished, red pulsing = needs you.

How to use:

1. The icon shows the program that runs now: when Claude ends, the session shows as a shell a few seconds later, and as Claude again when you start it.
2. Look at the dot next to each session name, pane header or group header.
3. "Finished" means no output for a few seconds after a burst of work (Settings > Notifications).

**Where:** Sessions panel, tab strip, pane headers  
**Setting:** `notifyOnIdle`, `idleSeconds`  
**Help link:** `help:status-dots`

### Filter the session list

Type in the box at the top of the sessions panel to show only matching sessions (name or folder).

How to use:

1. Click "Find a session…" at the top of the sessions panel and type.

**Where:** Sessions panel  
**Help link:** `help:filter-sessions`

### Reorder and group sessions

Drag sessions to reorder them and put them in named, coloured groups.

How to use:

1. Drag a session up or down (or right-click > Move up / Move down).
2. Right-click a session > Move to new group, or Move to <group>; drop a session on a group header to add it.
3. Click a group header to collapse it, double-click to rename it, drag it to move the whole group.
4. Right-click a group header: Rename, Move group up/down, Expand/Collapse, Open this group as splits, Ungroup all, Close all in group.

**Where:** Sessions panel / tab strip  
**Help link:** `help:reorder-groups`

### Session menu

Right-click a session (or its ... button) for rename, move, groups, splits, copy folder path, open folder in Windows Explorer and close.

How to use:

1. Right-click a session, or hover it and click ...

**Where:** Sessions panel / tab strip  
**Help link:** `help:card-menu`

### Launchers

Your own one-click starters: a Claude session, a shell or a command, in a folder you choose, with options, a first message and a group.

How to use:

1. Settings > Launchers > + Add launcher. Fill in Name, Type, Folder and the optional fields.
2. Each launcher is one row in Settings: click it to open or close it.
3. "Run now" tests it; your launchers appear in the + menu.
4. Older "projects" in config.json become launchers once, automatically.
5. A tool can add one for you: "launchers": [{"name": "App", "folder": "C:\\code\\app", "kind": "claude"}] in config.json; each is added once.
6. Claude options are limited to an allow-list (see "Launcher Claude options allow-list"); --add-dir and --dangerously-skip-permissions work only here, in your own launchers.

**Where:** + menu; Settings > Launchers  
**Setting:** `projects`, `launchers`  
**Palette:** *Claude in **, *Shell in **  
**Help link:** `help:launchers`

### Launchers that start by themselves

A launcher can start at a time you choose, for example a Claude session that tests your website every morning.

How to use:

1. Settings > Launchers: open a launcher and choose under Start by itself: every day, Monday to Friday, on chosen days or every few hours. A Claude launcher needs a first message.
2. It opens in the background and a message says so. The row of the launcher shows the next time and what happened last.
3. Chilli must be open and the computer awake. If it was not, a launcher still starts up to 2 hours late; after that it is marked as missed.
4. It is skipped while its last session is still working or waits for your answer, or when 5 of its sessions are still open.
5. If it uses the browser while you are away, turn on Settings > Preview > Agents may use the browser in every session. Otherwise it waits for your click.
6. Pause all stops every schedule until you click Continue. Times that pass meanwhile are not caught up.
7. Only you set a time, by hand. Agents, config.json and suggestions cannot, and a launcher that something else changed does not start, nor when the settings for Claude or the shell changed since. Launchers that skip permissions or use --add-dir always need your click.
8. At most 20 launchers can have a time.

**Where:** Settings > Launchers  
**Help link:** `help:launcher-schedule`

### A second account for Claude Code or Codex

A launcher can keep an agent's sign-in, settings and conversations in a folder of its own, so two accounts run side by side.

How to use:

1. Click + and choose "Claude with another account…". Type a name such as "work" and press Enter. For Codex: Settings > Launchers > Use another account.
2. A session opens. Sign in there once with the agent itself. Chilli never reads or copies sign-in files.
3. The account is now a launcher in the + menu. Its folder is in your home folder, for example "~/.claude-work".
4. It starts with its own settings, plugins, MCP servers and conversations. Nothing is copied from your usual account.
5. Your usual account stays signed in: each account keeps its own sign-in. Only a key you set yourself for every shell, such as ANTHROPIC_API_KEY or CLAUDE_CODE_OAUTH_TOKEN, is used by all of them.
6. To use a folder you already have, choose it as Account folder of a launcher.
7. The session shows the folder on its card and in the status bar, and comes back with the same account. When the folder is gone the session is not started; another account is never used instead.
8. A saved workspace keeps only the folder of such a session, not its conversation.

**Where:** + menu; Settings > Launchers  
**Palette:** *Claude with another account…*  
**Help link:** `help:account-folder`

### Codex conversations come back

After a restart of the computer, a tab that ran Codex continues the same conversation.

How to use:

1. Nothing to do. While Codex runs, Chilli notes which conversation file it has open, and starts the tab with codex resume and that id.
2. When it cannot tell which conversation is meant, the tab comes back as a plain shell. It never takes the most recent one.
3. OpenCode conversations do not come back by themselves.

**Where:** Sessions  
**Help link:** `help:codex-resume`

### Snippets and quick actions *(config / command line only)*

Text you send to the current session from the palette, defined in config.json.

How to use:

1. Add "snippets": [{"name": "Review", "text": "Review my changes\r"}] to config.json (\r = Enter).
2. "quickActions": [{"label": "/compact", "text": "/compact\r"}] works the same way.
3. In the palette they show as "Send: <name>" and "Send <label>".

**Where:** Palette (config.json only)  
**Setting:** `snippets`, `quickActions`  
**Palette:** *Send: **, *Send **  
**Help link:** `help:snippets`

### Trim history of idle sessions *(config / command line only)*

Optional: clears the scrollback of background sessions that were quiet and unvisited for a while, to save memory.

How to use:

1. Set "idleScrollbackTrim" in config.json to a number of minutes (0 = off, the default).
2. The session host keeps the full history; only the window's copy is cleared.

**Where:** config.json only  
**Setting:** `idleScrollbackTrim`  
**Help link:** `help:idle-trim`

### Captured images

When a session prints the path of an image (a screenshot Claude took), a small preview appears in a strip at the top right. In a shell it is also beside the line that names the image.

How to use:

1. Click a preview to open the image in the viewer; Clear hides the strip.
2. Turn the inline previews off with "ui": {"inlineImages": false} in config.json.

**Where:** Terminal, top right  
**Setting:** `ui.inlineImages`  
**Help link:** `help:captured-images`

### Workspaces

Save the open sessions (folders, names, groups, split layout, text size, tab strip, Claude conversation ids) to an encrypted file and open them again later.

How to use:

1. Palette "Save workspace…" opens Settings > Workspaces: type a name, keep "Windows account" protection or tick "Protect with a passphrase" (10+ characters, cannot be recovered).
2. The same page lists them; Open adds its sessions next to yours (nothing is closed). Rename, Delete and Export are in the list.
3. Claude sessions resume their conversation only after you pick "Resume conversations"; no saved command is ever run.
4. Files: %APPDATA%\Chilli\workspaces\*.emws (with a .bak). Details: docs/WORKSPACES.md.

**Where:** Settings > Workspaces; palette  
**Palette:** *Workspaces…*, *Save workspace…*  
**Help link:** `help:workspaces`

### Phone access

See your sessions on your phone, on any network, and answer their questions if you allow it. Off by default.

How to use:

1. Settings > Phone: choose a phone password and how to connect, press Connect a phone and scan the code with the phone's camera. The code works once, for 2 minutes; the phone then asks for the password. Without it a link or a borrowed phone opens nothing.
2. On the phone a Claude session opens as a chat; Terminal shows its screen. The ... button copies the link of the session, its ID, the command to continue it and all links in it. Every session has its own address.
3. Open on phone… in the menu of a session shows a code that opens exactly this session.
4. With answers allowed: write or speak a message and add up to 5 photos or files (15 MB each). They are kept in a private folder on the computer for 7 days. Speech is turned into text by the phone's browser, not by Chilli.
5. Scroll to the top or press Show earlier messages to read the whole conversation; Show all opens a long text. Pictures show in the chat on a phone that may answer.
6. Lock now on the phone, or Lock all phones in Chilli, asks for the password again. So do 5 minutes away. Five wrong tries remove the phone.
7. Ways to connect: a free Cloudflare address (no account, new after Chilli closes), Tailscale for your own devices only, Tailscale with a public address, or your own address through a Cloudflare tunnel or server. With all but the first, the address and your phones stay. Chilli shows what is missing and installs nothing by itself. How: docs/REMOTE.md.
8. A new phone can look, not answer. Allow answers… gives it Yes and No as buttons and short messages to a waiting Claude, until phone access stops. Other choices, like "don't ask again", stay on the PC.
9. Alerts and sound on the phone work only while the page is open. Nothing arrives when it is closed.
10. While it is on, the status bar shows "Phone access on" with Stop. It also switches itself off after the time you set. Risks: docs/REMOTE-SECURITY.txt.

**Where:** Settings > Phone  
**Palette:** *Phone access…*, *Phone access: stop now*  
**Help link:** `help:phone-remote`

### Shells on the phone

Type commands into your plain shells from a paired phone. Off by default.

How to use:

1. Settings > Phone > Type commands in shells: Turn on…, and confirm. Anyone with a paired phone and its password can then run any command on this computer.
2. On the phone: a command box, extra keys and recent commands. Several lines ask first.
3. Turn off works at once. It is off again after phone access stops.

**Where:** Settings > Phone  
**Help link:** `help:phone-shell`

### Local chats on the phone

Read and continue your chats with local models from a paired phone. The model works on the computer. Off by default.

How to use:

1. Settings > Phone > Chats with models on this computer: Turn on. Every paired phone can then read these chats.
2. On the phone, press Chats: open a chat, start a new one, search, choose the model, attach files (up to 15 MB each), change a question or stop an answer. You also see how full the context is, can compact a long chat, and choose answer length and creativity.
3. Writing needs Allow answers for that phone, as for a Claude session.

**Where:** Settings > Phone  
**Help link:** `help:phone-chats`

### Stay awake for the phone

Keeps the computer awake while phone access is on, so that the phone can reach it. Off by default, and only on mains power.

How to use:

1. Settings > Phone > Keep awake while phone access is on.

**Where:** Settings > Phone  
**Help link:** `help:phone-awake`

### chilli-cli (script your sessions) *(config / command line only)*

A console tool that opens sessions in Chilli, types into them, waits for output and reads the screen: for scripts, build tools and Claude Code itself.

How to use:

1. chilli-cli new --cwd C:\work\app --name tests --json, then chilli-cli send <id> "npm test" --enter.
2. chilli-cli wait <id> --match "Tests:" --timeout 600 (exit code 0 ok, 1 error, 2 timeout); chilli-cli capture <id> --lines 40.
3. Also status, list, resize, kill; --json everywhere. Sessions it starts are normal sessions you can watch and type into.
4. It talks only to a pipe owned by your Windows user and served by the Chilli.exe next to it. An older session host answers host_too_old until it is restarted. Details: docs/CLI.md.

**Where:** Command line (chilli-cli.cmd)  
**Help link:** `help:chilli-cli`

### Keep the PC awake

While an agent works, Windows does not go to sleep. When all are finished or wait for you, it may sleep again.

How to use:

1. The status bar says "PC stays awake" while it is on. The screen can still turn off and lock, unless you turn on "Keep the screen on too".
2. On battery it is off unless you turn on "Also on battery".
3. About a minute after the last agent stops, normal sleep is allowed again. Closing the Chilli window also ends it.
4. Closing the lid puts the PC to sleep, unless you turn on "Also with the lid closed". Chilli then changes what the system does when the lid closes, only while an agent works, and puts it back afterwards. Unplugged, staying awake ends below 20% battery. Do not put the closed PC in a bag then: it gets hot.
5. macOS asks for an administrator password once. It allows your user, and so any program you run, to switch sleep on and off, nothing more. Turn the lid switch off before you delete Chilli: that removes the permission. If a Mac ever stays awake for good, run in Terminal: sudo pmset -a disablesleep 0

**Where:** Status bar; Settings > Keep awake  
**Setting:** `keepAwake.on`, `keepAwake.screen`, `keepAwake.battery`  
**Help link:** `help:keep-awake`

## Claude

### How long Claude conversations are kept

Claude sessions that Chilli starts keep conversations for a year. Claude Code on its own deletes them after 30 days.

How to use:

1. A number in your own Claude Code settings always counts instead of the year.
2. A claude you type yourself in a shell, or start outside Chilli, follows its own setting and can delete all old conversations, also those of Chilli sessions.
3. To change that too: Settings > Launchers, at the bottom, pick the days and press Change…
4. The exact change is shown first. Only that one setting of Claude Code is written. A copy of the file as it was before the first change is kept beside it.
5. Account folders have their own settings. Settings in a project folder do not change the year of a Chilli session.

**Where:** Settings > Launchers  
**Help link:** `help:claude-keep`

### Task queue

Write a list of tasks for a session. Each one is sent when the session is idle at an empty input. It waits when you type or the session asks something, and pauses on an error, a limit or anything unclear.

How to use:

1. Right-click a session > Task queue, or run "Task queue" from the palette.
2. Write a task and press Ctrl+Enter or Add task. Change the order, edit or remove tasks that were not sent yet.
3. "Sent, agent went idle" does not mean the work is right: check the results.
4. After a restart of Chilli the queue is paused and shows its tasks in full. Read them, then press Resume.
5. A question anywhere in the last part of the reply holds the queue, also one above a list of choices. "Send next anyway" goes on without an answer.

**Where:** Session menu; palette; status bar while in use  
**Palette:** *Task queue*  
**Help link:** `help:task-queue`

### Continue after the usage limit

Turn it on for one session: when the usage limit resets, Chilli sends your continue text once, only if the session still stands at the limit with an empty input. The switch and the text are kept when the window restarts.

How to use:

1. Open Task queue in that session and tick "Continue this session after the reset". You can change the text. After a restart of the window the switch waits: a notice shows your text, and you press Go on once. It goes off when the agent ends or another one takes its place, and after a restart of the computer or of the background part.
2. One tick is one send. What was sent, and when, is shown in the Task queue.
3. Claude Code can often continue by itself. When it says so on the screen, Chilli sends nothing.
4. The reset time comes only from the agent. When it is unknown, Chilli says so and sends nothing.
5. Codex and OpenCode are prepared from their documentation and not checked with the real programs yet.

**Where:** Task queue; plan usage in the status bar shows the countdown  
**Help link:** `help:continue-after-reset`

### Codex usage limits

While a Codex session is open, the status bar shows how much of the 5-hour and weekly limit is used.

How to use:

1. The numbers come from the records Codex writes on this computer, so they are as old as its last reply there.
2. What a record does not say, or a window whose reset time is over, shows as "unknown".
3. Not checked with the real Codex yet: a new version of Codex may write its records differently.

**Where:** Status bar, while a Codex session is open  
**Help link:** `help:codex-limits`

### Context window and plan usage

Status bar chips with the exact context use of this Claude session and your 5-hour / weekly plan usage.

How to use:

1. Start the session from Chilli (+ or a launcher) so Claude reports exact numbers.
2. Click either chip for details: tokens left, model, session cost, reset times, and buttons that send /context, /usage, /cost or /compact.
3. Sessions not started by Chilli show an estimate; "claude.contextWindow" sets the window size used for it.

**Where:** Status bar (Claude sessions)  
**Setting:** `claude.contextWindow`  
**Help link:** `help:context-chip`

### Activity

The commands Claude runs in this session, like the terminal panel of a code editor: builds, tests and everything else, with their output live.

How to use:

1. Press the shortcut, click the Activity chip, or pick "Activity" in the palette. Each session has its own: it is open only where you opened it.
2. "Terminals": running commands on top, finished ones below. Click one to see its output; colours and progress bars look as in a terminal. Scroll up to read, scroll down to follow again.
3. The buttons next to the command copy its output, or copy the command and open a shell in its folder (nothing is run).
4. "All steps": everything Claude did, one line each: commands, file changes, searches, web, sub-agents. Click a line for details; filter by text or kind.
5. Tokens and passwords are hidden; "Show secrets" in "All steps" shows them. Nothing is read while the view is closed.
6. In a very long chat the oldest steps keep only the start of their output, and say so. The whole text stays in Claude's own record.

**Where:** Viewer pane; Activity chip  
**Shortcut:** `Ctrl+Shift+A`  
**Setting:** `activity.previewLines`, `activity.pollMs`  
**Palette:** *Activity*, *Activity: commands only*, *Activity: errors only*  
**Help link:** `help:activity`

### Files in this session

What this conversation touched: files Claude edited with the lines added and removed, pictures you sent, pictures Claude took or opened, and files it mentioned.

How to use:

1. Click the Files chip in the status bar (or the palette entry). It follows the session you are in.
2. "Edited" shows + and - lines and five squares, like a pull request: all edits of this conversation added up, also those made by shell commands.
3. "Pictures" shows them as small images. Click one to open it, even when the file itself is gone.
4. Click a file to open it; right-click for open with, add path to session, copy path, show in Windows Explorer.

**Where:** Files chip; viewer pane  
**Palette:** *Files and images in this session*  
**Help link:** `help:files-feed`

### Notifications

The bell lists sessions that finished or exited; questions are in the "Needs you" list. Desktop pop-ups tell you when Chilli is in the background.

How to use:

1. Click the bell in the title bar. Click an item to go to that session.
2. "Desktop pop-ups" in the bell, or Settings > Notifications > Desktop pop-ups. Clicking a pop-up opens that session.
3. Entries for other sessions have an Open button that goes there.
4. "Send a test notification" in the palette, or Send test in Settings > Notifications, shows how it looks.

**Where:** Title bar bell  
**Setting:** `notify.toast`  
**Palette:** *Send a test notification*  
**Help link:** `help:notifications`

### "Finished" and "needs you" notifications

Chilli notices when a busy session goes quiet (finished) and when Claude shows a permission prompt or question (needs you).

How to use:

1. Settings > Notifications: "Tell me when a session finishes" and "Finished after" (seconds).
2. The same notification is not repeated for a minute or two.

**Where:** Settings > Notifications  
**Setting:** `notifyOnIdle`, `idleSeconds`  
**Help link:** `help:finished-detection`

### Status chips *(config / command line only)*

Buttons in the status bar that type a command into the Claude session (none for new users; add your own under statusChips in config.json).

How to use:

1. Set "statusChips": [{"label": "/compact", "text": "/compact\r"}] in config.json.
2. They show only in Claude sessions and only when there is room (hidden below 1150 px).

**Where:** Status bar (wide windows)  
**Setting:** `statusChips`  
**Help link:** `help:status-chips`

### Keys inside a Claude session

Shift+Enter types a new line in Claude's prompt; Ctrl+B goes to Claude (run in background), not to the sessions panel.

How to use:

1. In a Claude session press Shift+Enter for a new line.
2. Ctrl+B there is Claude's own key. Use the title-bar button to show or hide the sessions panel.

**Where:** Claude sessions  
**Shortcut:** `Shift+Enter`, `Ctrl+B (in a Claude session)`  
**Help link:** `help:claude-keys`

### This session's id (CHILLI_SESSION_ID)

Every session Chilli starts knows its own number in CHILLI_SESSION_ID (and CHILLI_TAB_ID), so Claude can say "split below this session".

How to use:

1. PowerShell: $env:CHILLI_SESSION_ID. cmd: %CHILLI_SESSION_ID%.
2. Set for PowerShell and cmd sessions, Claude sessions and command launchers started by this window; sessions that were already running keep no value.

**Where:** Inside every session  
**Help link:** `help:ui-agent-env`

### Let agents see and use the preview

Claude and other agents can open websites and local pages in the preview of their session and use them like a person: read, click, fill forms, take pictures and videos, all that Playwright can do. One switch allows it.

How to use:

1. Off by default. When an agent needs it, Chilli asks in "Needs you"; click Allow for this session, or Always allow for every session, also after a restart. Or use … > Let agents use the browser. The start page and the first empty preview offer it too.
2. An option in the … menu that can be on or off shows On or Off at the end of its row.
3. Then just ask, for example: open my site in the preview, check it at phone width and fix the errors in the console. Commands for agents: chilli-cli preview help.
4. You see what an agent does: a cursor with the chilli glides over the page, clicks, types, grabs and scrolls, and a thin frame shows that it works. It works for every agent, in the strong colour of your theme. Turn it off in Settings > Preview > Show the cursor of agents.
5. Ask for a recording and the agent makes a moving GIF or a video of what it does, for a pull request or a chat (chilli-cli preview video start --gif). A GIF holds up to a minute.
6. A test can be done again: the agent keeps its steps as commands in a file (chilli-cli preview steps start), and chilli-cli preview run FILE does them again. Passwords are not kept; there it hands the page to you.
7. Below the page you read the step now, for example: Claude: Clicking "Save". Click it for the last steps. Pause gives you the page: agents wait and do not see it until you click Continue.
8. For a sign-in, a captcha or a payment an agent can hand the page to you. A line above the page and a card in Needs you say what to do; click Done and it goes on. Meanwhile it does not see the page.
9. With 1Password and its command line program (op) on your computer, Fill from 1Password is beside Done. 1Password asks you, and the sign-in goes into the page; the agent is never told the password. Turn on Integrate with 1Password CLI in 1Password, Settings > Developer.
10. Before an agent clicks a button that buys, deletes, sends or gives access on a website, you are asked: allow once, do not allow, or allow all on this site in this session. It goes by the words on the button, so it is no lock against a page that hides what a button does. Turn it off in Settings > Preview, for example for a night without questions.
11. An agent can test like a person: it checks a page at every size for errors, broken pictures, missing names and parts that stick out (chilli-cli preview audit), and gets the files that its own clicks download. They are deleted after 10 minutes.
12. Claude Code, Codex and OpenCode know about it by themselves when they start in a Chilli session. Tell another agent once: "You run in Chilli, read chilli-cli guide and chilli-cli preview help".
13. Your own sign-ins stay yours: scripts, cookies, saved storage, made-up answers and the content of requests work only in incognito tabs that an agent opened itself. The clipboard, the camera and the microphone are never for agents.
14. A program can use only the preview of the session it was started in. Each new session has a secret key for that (CHILLI_SESSION_KEY); programs outside Chilli are refused. Sessions started while the background part is still an older version have no key and work as before (Finish update in the status bar).
15. Take back Always allow in Settings > Preview > Agents may use the browser in every session.
16. To let agents look from the start: put "preview": {"allowAgent": true} in config.json. Websites, clicking and typing need your click first.
17. While it is on the pane shows "Agents can see this preview", "Agents can use this preview" or "Agents can use this browser"; click it to turn access off.
18. While the preview is signed in, agents are blocked until you click "Agents blocked: signed in" and allow it; that ends when the preview closes. No call returns cookies.
19. What a button on your page does, it really does, also when an agent clicks it.
20. When you allowed it, agents act as you on websites where you signed in yourself in this preview, and text on a website can try to trick them. Turn it off when the work is done.
21. Agents may open and read only localhost pages, and local files from a folder you opened in the preview yourself in this run; LAN and allowHosts pages stay yours. Websites only when you allowed the browser.
22. Every call is logged without content in %LOCALAPPDATA%\Chilli\logs\preview-agent.log. Details: docs/BROWSER-AGENT-API.txt.

**Where:** Preview pane, … menu and footer  
**Setting:** `preview.allowAgent`  
**Help link:** `help:preview-agent`

### API keys for your projects

Save keys for Coolify, PostHog or any service once. Claude and other agents use them by name and do not see them.

How to use:

1. Easiest: ask Claude, for example "Set up the API key for Umami". It finds the address and everything else. A box opens, you paste the key, Chilli saves it and tests it, and Claude goes on. Claude does not see the key.
2. Or Settings > API keys > Add key: choose one of 28 ready services, such as GitHub, Stripe, OpenAI or Figma, and paste the key. You can also import a .env file. Chilli keeps the keys encrypted for your user account.
3. Then ask, for example: "Look at my Coolify applications". The agent uses chilli-cli keys.
4. Check the server that the box shows in large letters: your key goes there. Claude cannot change a saved key or where it goes.
5. A key that is old or refused: ask Claude to replace it, or use Edit. The settings show for each key if the service takes it.
6. With an address, Chilli sends the request itself, only to that address, and gives the agent the answer.
7. For tests and scripts turn on "Commands may use it": one command gets the key as a variable. Chilli hides it in what the command prints, but the command itself can read it.
8. Chilli asks you before a key is used. Allow this time, Always read, or Always everything: then the project does whatever the key may do without more questions, also change and delete. Take it back with Ask again in the settings.
9. For work at night: Settings > API keys > Use keys without asking turns the questions off for all keys. Commands (keys run) use only keys with "Commands may use it", and Claude Code may ask by itself before it runs one.
10. For Always everything, create the key at the service with only the rights Claude needs: they are the limit. A new value for the key ends it.
11. Always counts for the whole project: also for another agent that you let type into a session of that project.
12. This stops a key from getting into a chat by accident. It does not stop a program on this computer that really tries. Use keys with few rights, and replace keys you already pasted in a chat.
13. Sessions with a local model, watchers, sessions they steer and sessions that an agent started and you have not opened get no keys.

**Where:** Settings > API keys  
**Help link:** `help:api-keys`

## Files & editor

### File explorer

A folder tree of the current session's folder, with Files, Changes (git) and Find tabs. It updates as files change.

How to use:

1. Press the shortcut or the folder button in the title bar.
2. Click a file to view it; hover a row and click @ to insert its path into the session; drag a row onto the terminal.
3. Right-click a row: open in the editor or viewer, open with another app, New shell / New Claude session here, Add path to session, Copy path, Show in Windows Explorer.
4. Drag its edge to resize.

**Where:** Left of the terminal  
**Shortcut:** `Ctrl+Shift+E`  
**Setting:** `ui.explorer`, `ui.explorerWidth`  
**Palette:** *Toggle file explorer*  
**Help link:** `help:explorer`

### Ask about these lines

Choose lines of a difference in the Git view, write a question, and it goes to the session of that folder with the file and line numbers.

How to use:

1. Click a line number. Shift+click or drag takes more lines.
2. With the keyboard: Tab to the lines, up and down choose, Shift takes more, Enter goes to the question.
3. Enter sends it. Nothing is sent while the session asks you something or holds unsent text.

**Where:** Git view > a difference  
**Help link:** `help:git-ask`

### Git view (history, changes, who changed a line)

Shows the commits of the repository with a graph of its branches, what each commit changed, the history of one file and who changed each line. It only reads; it never changes your repository.

How to use:

1. Open the file explorer, click the git icon (Changes) and press History.
2. Click a commit to see its message and files; click a file to see its changed lines.
3. Click a changed file in the Changes tab to compare it with the last commit.
4. Right-click a file and choose File history (git) or Who changed each line (git).
5. With several projects in the folder, choose the project at the top left.
6. Pick a branch or type in "Find a commit" at the top.

**Where:** File explorer > Changes > History; right-click a file  
**Palette:** *Git history*, *Git: history of this file*, *Git: who changed each line*  
**Help link:** `help:git-view`

### Changes (git status)

The file explorer's Changes tab lists modified, added, deleted and untracked files of the repository.

How to use:

1. Open the file explorer and click the git icon (Changes).
2. The first time in a repository Chilli asks: "Show changes in this folder?". Git runs there only after you press the button.
3. A folder with several projects inside: each one has its own section with branch and changes, also when the folder itself has no git. Chilli looks two folders deep, for up to 30 projects.
4. For several projects there is one question. Take the tick away from a project you do not trust.
5. The Files tab then shows a letter behind changed files (M changed, A added, U new) and a dot on their folders.
6. Settings > Git folders lists the folders you allowed; Remove makes Chilli ask again.

**Where:** File explorer > Changes; Settings > Git folders  
**Help link:** `help:changes`

### Find files by name

The file explorer's Find tab searches file names under the current folder.

How to use:

1. Open the file explorer, click the magnifier tab, type 2 or more letters.

**Where:** File explorer > Find  
**Help link:** `help:find-files`

### Quick open (go to file)

Type part of a file name to open it; your recent viewer files are listed first.

How to use:

1. Press the shortcut and type.
2. "Open file…" in the palette opens a full path you type.

**Where:** Palette  
**Shortcut:** `Ctrl+P`  
**Palette:** *Go to file*, *Open file…*, *<recent file>*  
**Help link:** `help:quick-open`

### File viewer

Shows Markdown, code with colours, images, SVG, PDF, audio/video, CSV tables, JSON trees, zip contents and a hex preview of other files.

How to use:

1. Click a path in the terminal, an explorer row or a Files row. Each opens in a viewer tab.
2. Big files show the first or last 1 MB ("Show the start / end").
3. The header shows only what fits: pencil (edit) for text Chilli can edit, open externally and ... (more) for real files; panels (Activity, Files, Preview) show just the title and x.
4. Drag a tab to another place, or press Ctrl+Shift+Left or Right while the tab has the keyboard. Escape puts a dragged tab back.
5. The header x closes all viewer tabs and the viewer; a tab's own x (or middle click) closes only that tab. Unsaved edits are asked about first.
6. Right-click a tab: Close tab, Close other tabs, Close all tabs. Ctrl+W closes the active tab while the focus is in the viewer (in the terminal Ctrl+W stays delete-word).
7. Drag the viewer's left edge to resize. The width stays, whatever you open, and each session has its own. Double-click the edge to reset it.

**Where:** Right of the terminal  
**Shortcut:** `Ctrl+W (in the viewer)`, `Middle-click a viewer tab`  
**Help link:** `help:viewer`

### Pictures: next, zoom, full view

A picture in the viewer has the other pictures of its folder beside it, zoom, and a view that fills the window.

How to use:

1. Arrows at the sides, or Left and Right, show the previous and the next picture of the folder in the same tab.
2. - and + zoom; pinch, or Ctrl+wheel, zooms at the pointer. Drag a big picture to move it.
3. Double-click the picture, or click the percentage: full size and back. 0 = fit, 1 = full size.
4. F or the last button fills the whole window; Esc goes back.
5. The keys work after a click on the picture.

**Where:** File viewer, with a picture open  
**Help link:** `help:gallery`

### Open with, reveal, copy path

Every file (explorer, viewer header and tabs, Files view, palette) offers the same menu.

How to use:

1. Right-click a file, or the ... button in the viewer header.
2. Open in viewer, Edit in Chilli, Open in external editor ("editor" in config.json, default Notepad), Open with default app, Show in Windows Explorer, Copy path.
3. With a file open, the palette lists the same actions for it.

**Where:** Every file context  
**Setting:** `editor`  
**Palette:** *Edit this file in Chilli*, *Open this file in external editor*, *Open this file with default app*, *Show this file in Windows Explorer*, *Copy this file's path*  
**Help link:** `help:file-menu`

### Built-in editor

Edit a text file inside Chilli. Saving keeps its encoding, BOM and line endings and refuses if the file changed on disk.

How to use:

1. Open a file, press the pencil (or "Open in Chilli editor").
2. Ctrl+S save, Ctrl+Z / Ctrl+Y undo / redo, Ctrl+F find (Enter / Shift+Enter, F3), Ctrl+L go to line, Tab inserts a tab, Esc closes the find bar.
3. A dot on the viewer tab marks unsaved changes; closing asks Save / Don't save / Cancel. "Done" goes back to the read-only view.
4. Files over 2 MB, or not UTF-8 / UTF-16, open read-only.

**Where:** Viewer pane  
**Shortcut:** `Ctrl+S`, `Ctrl+Z`, `Ctrl+Y`, `Ctrl+Shift+Z (in the editor)`, `Ctrl+F`, `F3`, `Ctrl+L`, `Tab`, `Esc`  
**Help link:** `help:editor`

### Scripts are never run

Scripts (.ps1 .bat .cmd .js .py .sh .reg ...) open as text with a yellow "Script: Chilli never runs it" line.

How to use:

1. You can still edit them with the pencil.
2. "Open with default app" on a script only shows it in Windows Explorer.

**Where:** Viewer  
**Help link:** `help:scripts-safe`

### Clickable paths and links

File paths printed in the terminal open in the viewer, folder paths open in the explorer; web links open with one click: localhost in the preview, others in your browser.

How to use:

1. Click a path (path:line or file(line,col) jumps to the line). Quoted paths with spaces, ~\..., .\ and ..\ paths (from the session's folder), file:/// and forward slashes work; a path that wraps onto the next line is one link.
2. Click a folder path: the explorer opens at that folder (↩ on its top row goes back to the session folder). Shift+click any path: reveal it in Windows Explorer.
3. A path that does not exist shows "Not found" with Copy path and, when its folder exists, Open parent folder.
4. Click a web link; hover it first to see where it really goes. While a program in the session uses the mouse, use Ctrl+click.
5. Ctrl+click a localhost link to open it in your browser instead of the preview. Right-click any web link to choose.
6. Chilli asks first when a link's text names another site than the one it goes to.

**Where:** Terminal  
**Shortcut:** `Ctrl+click`, `Shift+click`  
**Help link:** `help:paths-links`

### Attach and drop files

Adds file paths to the current session: pick files, drop them from Windows Explorer, or paste copied files or an image.

How to use:

1. Click the "Attach" chip (or the palette entry) and pick files.
2. Drag files from Windows Explorer onto the terminal.
3. Ctrl+V with copied files pastes their quoted paths; a copied image is saved as a PNG and its path pasted.

**Where:** Status bar Attach chip  
**Palette:** *Attach files to the session*  
**Help link:** `help:attach`

### Rich input box

A larger text box for writing a long prompt before sending it to the session.

How to use:

1. Press the shortcut or click the "Rich input" chip.
2. Enter = new line, Ctrl+Enter = send, Esc = close.
3. Attach adds files, Speak starts the voice input of your system. The words go into the box; you send them.

**Where:** Status bar  
**Shortcut:** `Ctrl+G`  
**Palette:** *Rich input*, *Speak a message*  
**Help link:** `help:rich-input`

### Localhost preview

A pane next to the terminal that shows your local web app (localhost, 127.0.0.1, [::1] or a local .html file), or a website, with phone, tablet and desktop sizes and a console / network panel. Every session has its own.

How to use:

1. Click the globe in the title bar, or press the shortcut. It shows the tabs of this session as you left them, or an empty tab. A click again only hides them. A dot on the globe means this session started a local site.
2. Type an address (5173, localhost:3000, example.org) or words to search for. Pages you opened before are suggested while you type.
3. Ctrl+L goes to the address, Ctrl+T opens a new tab, Ctrl+R loads the page again, and Ctrl+W closes the tab.
4. The size button lays the page out as on a phone (400), a tablet (820) or a desktop (1440) and scales it to fit; the button beside it turns it sideways.
5. If the server is not running, Chilli says so and opens the page by itself when it is up.
6. Close it with the × on its tabs or "Preview: close": its process ends, its memory is freed, and the next time starts with an empty tab. Closing the session does the same.
7. At most three previews stay loaded. One you have not looked at for longest gives its memory back and loads again when you return.

**Where:** Viewer pane (right); covers the window when it is narrow  
**Shortcut:** `not set`  
**Setting:** `preview`, `preview.engine`, `preview.devtools`  
**Palette:** *Preview: open a page…*, *Preview: reload*, *Preview: close*  
**Help link:** `help:preview`

### Preview fills the window

The preview over the whole window, for example to see a page at 1440. Your sessions run on behind it.

How to use:

1. Press the shortcut, or the corners button in the preview bar.
2. Esc, the same button or the shortcut brings the pane back.

**Where:** Preview pane, bar  
**Shortcut:** `not set`  
**Palette:** *Preview: fill the window*  
**Help link:** `help:preview-max`

### Preview tabs

Several pages in the preview of one session, like in a browser.

How to use:

1. Click + next to the tabs of the preview. A new tab shows the server of this session and the pages you opened before; × beside one or Clear forgets them.
2. A link that wants a new window opens in a new tab. A session can have 8 tabs.
3. Drag a tab left or right to move it, or press Ctrl+Shift+Left or Right on it. Pages and files mix freely.
4. Close a tab with × or a middle click. After the last one, the globe button starts with an empty tab.
5. When you close Chilli and open it again, each session has its tabs back. They load when you look at them. Incognito tabs do not come back.
6. The tabs of one session share their sign-ins, websites and pages of this PC apart. A tab with imported sign-ins stays on its own.

**Where:** Preview pane, tab row  
**Palette:** *Preview: new tab*  
**Help link:** `help:preview-tabs`

### Incognito tab

A tab of the preview that starts without any sign-in and forgets everything when you close it. Good for testing a site as a new visitor.

How to use:

1. … > New incognito tab in the preview, the button on an empty tab, or the command list.
2. The tab has a hat and glasses, and the bar below says Incognito. Each one is on its own: two incognito tabs do not share a sign-in. A window that its page opens belongs to it.
3. Pages you open there are not in the list of recent pages, and the tab does not come back after a restart.
4. An agent can open one for its own tests. There, and only there, it can also run scripts and read cookies. The bar below then says so; do not sign in to your own accounts in it.

**Where:** Preview pane, … menu  
**Palette:** *Preview: new incognito tab*  
**Help link:** `help:preview-incognito`

### Pick and ask

Click a part of a page in the preview, write a question, and send both to the session beside it. The agent gets the element, its styles and a picture.

How to use:

1. Press the pick button in the preview bar or the shortcut, then click a part of the page. Arrow up takes the part around it, Esc stops.
2. The part stays marked in the page while you write. Write what you want to know or change and press Enter. Shift+Enter makes a new line. Copy puts the question on the clipboard instead.
3. The text leaves out what you typed into fields, but the picture shows the page as you see it. Untick it if you do not want that. The picture is deleted after a day.

**Where:** Preview pane, bar  
**Shortcut:** `not set`  
**Palette:** *Preview: pick a part of the page and ask*  
**Help link:** `help:preview-pick`

### Open preview chip

When a terminal prints a local URL (for example "Local: http://localhost:5173/"), a small chip offers to open it in the preview.

How to use:

1. Start your dev server in a session; the chip "Preview localhost:5173" appears in the status bar.
2. It appears only when something answers at that address, and goes when the server ends.
3. Click it to open the preview. It never opens anything by itself; × hides it until a new URL is printed.

**Where:** Status bar, next to the folder chip  
**Help link:** `help:preview-chip`

### Preview console and network

Console messages, uncaught errors, and failed, blocked or slow requests of the previewed page, plus page info.

How to use:

1. Press the >_ button in the preview bar (the red number counts errors) or run "Preview: show console and network".
2. Console keeps the last 1000 entries (filter by level or text, Clear, Copy); Network keeps the last 500 failed / 400+ / blocked / slow requests, without headers or bodies; secret-looking query values show as redacted.
3. "Preview: copy console log" copies the log as text. Capture runs only while the panel is open (or Agent access is on).

**Where:** Preview pane, bottom panel  
**Palette:** *Preview: show console and network*, *Preview: copy console log*  
**Help link:** `help:preview-console`

### Preview screenshot

Copies a PNG of the previewed page to the clipboard.

How to use:

1. Run "Preview: screenshot" or … > Screenshot in the preview bar.
2. The file is also kept for 10 minutes in a private folder (%LOCALAPPDATA%\Chilli\preview-shots) and deleted when the window closes.

**Where:** Preview pane, … menu  
**Palette:** *Preview: screenshot*  
**Help link:** `help:preview-screenshot`

### Preview auto-reload

Reloads the preview when a file in the session folder (or the folder of a local .html file) changes. Off by default.

How to use:

1. … > Auto-reload on file changes in the preview bar.
2. node_modules and .git are ignored; most dev servers already reload by themselves.

**Where:** Preview pane, … menu  
**Help link:** `help:preview-autoreload`

### Stay signed in (preview)

The preview can stay signed in on websites and on pages of this PC, like a browser of its own, apart from Chilli and your browsers. Off by default.

How to use:

1. … > Stay signed in in the preview bar, or Settings > Preview. Then sign in on the site once.
2. If you turned it on before websites were part of it, On websites too in Settings > Preview adds them.
3. While it is off, the sign-in page of a website offers to turn it on. × hides the question until Chilli starts again, Don't ask again hides it for good.
4. The sign-ins count for all sessions. Incognito tabs never use or keep them.
5. Agents that you allowed to use the browser use these websites as you. They never get your cookies or passwords.
6. Google can refuse a sign-in in a browser that is built into a program. Then open that site in your normal browser.
7. Offer to save passwords in Settings > Preview is a separate switch, off by default: a password that is filled in can be used by an agent, and a page could show it.
8. Delete saved sign-ins… closes the preview and removes everything it saved from this PC; turning the option off does the same.
9. While the preview is signed in, a link to a port you have not opened since Chilli started asks first: a sign-in for this PC goes to every port on it.
10. It uses more memory while it is open, because it runs its own browser engine.
11. While a page of this PC is signed in, agents are blocked until you allow them for that opening.

**Where:** Preview pane, … menu; Settings > Preview  
**Setting:** `preview.openLinks`  
**Help link:** `help:preview-signin`

### Import sign-ins from a file

Use a sign-in you exported from your browser (cookies.txt or the JSON of a cookie extension) in the preview.

How to use:

1. … > Import sign-ins from a file…, choose the file, then tick the sites.
2. Only sites the preview can open are offered: this PC, and names in preview.allowHosts. Internet sites are left out.
3. Delete the file afterwards: anyone who has it can sign in as you. Chilli keeps no copy.
4. Chilli never reads the cookies of Chrome, Edge, Brave, Firefox or other browsers itself.

**Where:** Preview pane, … menu; Settings > Preview  
**Palette:** *Preview: import sign-ins from a file…*  
**Help link:** `help:preview-import`

## Splits

### Split panes

Several sessions side by side or stacked in one view. Each pane is a normal session.

How to use:

1. Split right or split down: a new session in the same folder. In a Claude pane Chilli asks: Claude session or shell.
2. Click a pane (or use the focus keys) to type in it; only the focused pane gets your keys.
3. "exit" in a pane, or its x, closes only that pane.
4. Below about 600 px wide the panes stack; a view holds at most 9 panes.

**Where:** Terminal area; pane headers  
**Shortcut:** `Ctrl+Shift+D`, `Ctrl+Shift+O`  
**Palette:** *Split right*, *Split down*, *Split right: new Claude session here*, *Split right: new shell here*, *New Claude session here (same folder)*, *New shell here*  
**Help link:** `help:splits`

### Move between panes

Moves the focus to the pane left, right, above or below.

How to use:

1. Alt+Shift+Arrows, or Ctrl+Alt+Arrows (some graphics drivers use those to rotate the screen).
2. Outside a split these keys reach your program as usual.

**Where:** Split view  
**Shortcut:** `Alt+Shift+Left`, `Alt+Shift+Right`, `Alt+Shift+Up`, `Alt+Shift+Down`, `Ctrl+Alt+Left`, `Ctrl+Alt+Right`, `Ctrl+Alt+Up`, `Ctrl+Alt+Down`  
**Help link:** `help:pane-focus`

### Resize panes

Make the focused pane bigger or smaller.

How to use:

1. Drag the line between panes; double-click it for equal sizes.
2. Ctrl+Alt+Shift+Right/Down = bigger, Left/Up = smaller.
3. "Equalize panes" (palette or pane menu) evens them out.

**Where:** Split view  
**Shortcut:** `Ctrl+Alt+Shift+Left`, `Ctrl+Alt+Shift+Right`, `Ctrl+Alt+Shift+Up`, `Ctrl+Alt+Shift+Down`  
**Palette:** *Equalize panes*  
**Help link:** `help:pane-resize`

### Zoom a pane

Shows only the focused pane; press again to show all. A zoomed pane stays zoomed after reopening.

How to use:

1. Press the shortcut, the zoom button in the pane header, or double-click the header.
2. Inside the built-in editor Ctrl+Shift+Z is redo.

**Where:** Pane header  
**Shortcut:** `Ctrl+Shift+Z`  
**Palette:** *Zoom this pane*, *Restore all panes*  
**Help link:** `help:pane-zoom`

### Move, take apart and close splits

Rearrange a split view or turn it back into separate sessions.

How to use:

1. Drag a pane's header onto another pane's edge to move it; drag any session from the list onto a pane edge to add it.
2. Pane menu (... or right-click the header): Split right/down, Zoom, Equalize, Move out of the split, Close splits (keep the sessions), Close this pane.
3. Group menu: "Open this group as splits" / "Close splits". Session menu: "Split with the current session", "Open the sessions in this folder as splits".

**Where:** Pane header; session and group menus  
**Palette:** *Move this pane out of the split*, *Close splits (keep the sessions)*, *Close this pane*, *Open the sessions in this folder as splits*  
**Help link:** `help:pane-menu`

### Layouts

Open a ready-made layout of new sessions in the current folder: Dev: 3 sessions, Claude + shell split, 2x2 grid, or your own.

How to use:

1. Palette: type "Layout:" and pick one; it opens new sessions in the current folder (nothing is closed, no command is run).
2. "Save current layout…" keeps the current split shape and session kinds as your own layout (up to 20).

**Where:** Palette  
**Palette:** *Layout: **, *Save current layout…*  
**Help link:** `help:layout-templates`

### Open new sessions as a split

New sessions can open next to the focused pane instead of on their own: from the + menu, the new-session keys, your launchers and chilli.cmd.

How to use:

1. Settings > Layout & size > New sessions open as: On their own (default), Split right or Split down.
2. The new pane runs what you asked for (Claude session, shell or launcher) in its folder, or the focused pane's folder if none is given.
3. One launch only: chilli.cmd --claude --cwd "C:\code\app" --split right (or down), whatever the setting.
4. Palette: "Split right: choose what to run" (or down) asks Claude session or shell. "Split right" alone asks only in a Claude pane. Before 1.5 it was called New session as split.
5. If the split is full (9 panes) or there is no room, it opens on its own and says so. Below about 600 px the panes stack.

**Where:** Settings > Layout & size; palette; command line  
**Setting:** `splits.newSessionAsSplit`  
**Palette:** *Split right: choose what to run*, *Split down: choose what to run*, *Claude session in the new pane*, *Shell in the new pane*  
**Help link:** `help:split-new-sessions`

### Splits come back

Your split layout is saved and restored when you reopen Chilli. Restored panes never re-run commands.

How to use:

1. Nothing to do: close and reopen the window.

**Where:** Automatic  
**Help link:** `help:splits-restore`

## Tab strip & layout

### Tab strip position

Sessions as a panel on the left (default) or right, or as a strip above or below the terminal.

How to use:

1. Settings > Layout & size > Where sessions are listed, or type "Tab strip" in the palette.
2. In a strip: the wheel scrolls it, ‹ › appear when it overflows, + at the end, x on each session, groups show as coloured chips.
3. On the right, drag the panel's left edge to resize it.

**Where:** Settings > Layout & size  
**Setting:** `tabs.position`  
**Palette:** *Tab strip: left*, *Tab strip: top*, *Tab strip: bottom*, *Tab strip: right*  
**Help link:** `help:tab-strip`

### Look of the session list

Arrange sessions by who needs you, by folder or by hand. Make them roomy, slim or a narrow strip of hexagons whose colour shows the state. The second line says what each session is doing.

How to use:

1. Click the three hexagons next to + and choose; the list changes at once.
2. "Needs you first" puts waiting sessions on top, then working, finished and quiet ones.
3. Dragging sessions and your own groups belong to "My order"; they are kept while you use another order.

**Where:** Next to + in the sessions list; Settings > Layout & size  
**Setting:** `list.arrange`, `list.size`, `list.line`  
**Palette:** *Session list: change the look*, *Session list: needs you first*, *Session list: by folder*, *Session list: my order*  
**Help link:** `help:session-list-look`

### Show or hide the sessions panel

Toggles the list of sessions (left or right panel).

How to use:

1. Press the shortcut or the panel button in the title bar. In a Claude session Ctrl+B goes to Claude, so use the button there.

**Where:** Title bar  
**Shortcut:** `Ctrl+B`  
**Setting:** `ui.sidebar`, `ui.sidebarWidth`  
**Palette:** *Toggle sessions panel*  
**Help link:** `help:sessions-panel`

### Panel sizes and interface size

Resize the panels, and scale text and panels together.

How to use:

1. Drag a panel's edge (double-click resets it), or Settings > Layout & size > Sessions panel width / File explorer width.
2. Ctrl + and Ctrl - make text and panels bigger or smaller together; Ctrl 0 resets. Also Settings > Layout & size > Interface size.

**Where:** Settings > Layout & size  
**Shortcut:** `Ctrl+=`, `Ctrl+-`, `Ctrl+0`  
**Setting:** `pz`, `font.size`  
**Palette:** *Zoom in*, *Zoom out*, *Reset zoom*  
**Help link:** `help:panel-sizes`

### Zen mode

Hides every panel so only the terminal is left; press again to bring them back.

How to use:

1. Press the shortcut, or Settings > Layout & size > Zen mode.

**Where:** Settings > Layout & size  
**Shortcut:** `Ctrl+\`  
**Palette:** *Zen mode (hide all panels)*  
**Help link:** `help:zen`

### Always on top

Keeps the Chilli window above other windows. One setting for the palette and Settings, remembered after a restart.

How to use:

1. Settings > Layout & size > Always on top, or the palette entry "Always on top: turn on / turn off".

**Where:** Settings > Layout & size  
**Palette:** *Always on top*, *Always on top: **  
**Help link:** `help:always-on-top`

### Window controls

Minimise, maximise and close; double-click the title bar to maximise or restore. Narrow windows (under ~820 px) show panels as overlays.

How to use:

1. Use the buttons at the top right, or double-click empty space in the title bar.

**Where:** Title bar  
**Help link:** `help:window`

## Search & palette

### Command palette

Search sessions, commands and files in one box.

How to use:

1. Press the shortcut, or click the search box in the title bar.
2. Type to filter; arrows to move; Enter to run. Typing 2+ letters also lists matching files in the current folder.

**Where:** Title bar search box  
**Shortcut:** `Ctrl+Shift+P`  
**Palette:** *<matching file>*  
**Help link:** `help:palette`

### Find in terminal

Searches the current session's text, including its history.

How to use:

1. Press the shortcut, type, Enter = next, Shift+Enter = previous, Esc closes.
2. Every match is highlighted and the bar shows "n of N".
3. Aa = match case, W = whole word. In windows under 560 px the bar spans the width.

**Where:** Top right of the terminal  
**Shortcut:** `Ctrl+Shift+F`  
**Palette:** *Find in terminal*  
**Help link:** `help:find-terminal`

### Quick notes

Sticky notes above your sessions, for anything you want to remember. A deleted note can be brought back, until you delete it forever.

How to use:

1. Press the shortcut or click the note in the title bar, and type. Every note saves itself.
2. Click + for another note. The dot changes its color. Drag the panel at its top; double-click there puts it back.
3. The folder button gives a note a group; the groups stand at the top. The pin keeps a note on top.
4. The bin deletes a note. Deleted at the top shows those notes, and each can be brought back, or deleted forever; Empty bin does that with all of them. Only you can do that, never an agent.
5. The clock shows earlier versions of a note, also of text that you removed.
6. Tell Claude or another agent to add a note: it uses chilli-cli ui note. Agents can add notes this way, not read or change them.
7. The notes are files in a folder of their own, which stays when you remove Chilli. Show in Explorer opens it, for example to copy the files.

**Where:** Title bar, note button  
**Shortcut:** `not set`  
**Palette:** *Quick notes*, *Quick notes: deleted notes*  
**Help link:** `help:notes`

### Help: features and how to use them

This panel: every feature, what it does, how to use it, its shortcut and setting, with a Try it button.

How to use:

1. Press the shortcut, the ? button in the title bar, "Help: features" in the palette, or Settings > Help.
2. Type to search; Up/Down move, Enter opens, Esc closes. Deep links: Chilli.exe --action help:splits.
3. While a full-screen program (htop, mc, vim) runs, F1 goes to that program instead.

**Where:** Title bar ?  
**Shortcut:** `F1`  
**Setting:** `help.tourDone`  
**Palette:** *Help: features*, *Help: shortcuts*, *Help: what's new*, *Help: tour*  
**Help link:** `help:help`

### Hands-on tour

Six small tasks you do yourself in a practice session: start, type, split, find, open a file, rename. Chilli lights up what to use and notices when it is done. Skip any time; you can replay it.

How to use:

1. Run "Help: tour" from the palette to see it again.

**Where:** Bottom right, once  
**Setting:** `help.tourDone`  
**Help link:** `help:tour`

## Terminal

### Copy and paste

Right-click copies the selection (or pastes when nothing is selected); Ctrl+C copies a selection, Ctrl+V pastes.

How to use:

1. Select text and right-click, or press Ctrl+C (without a selection Ctrl+C goes to the program).
2. Ctrl+V or right-click pastes. Ctrl+Shift+C / Ctrl+Shift+V also work.
3. "Copy on select" (Settings > Terminal) copies as soon as you select.

**Where:** Terminal  
**Shortcut:** `Ctrl+Shift+C`, `Ctrl+Shift+V`, `Ctrl+C (with a selection)`, `Ctrl+V`, `Right-click`  
**Setting:** `copyOnSelect`  
**Help link:** `help:copy-paste`

### Text starts at the bottom

A new terminal begins at the bottom and grows upwards, as in a chat. Programs that use the whole screen, such as vim, look as always.

How to use:

1. To start at the top, choose Top in Settings > Terminal > Text starts at. Open sessions change at once.

**Where:** Settings > Terminal  
**Setting:** `textFrom`  
**Help link:** `help:text-from-bottom`

### Copy clean

Copies the selection without trailing spaces and without the indent that all its lines share. Code keeps its own indent.

How to use:

1. Select text, then Shift+right-click and choose Copy clean, or find it in the command list.
2. Copy as one paragraph also joins hard-wrapped lines of text. Lists, headings and code blocks keep their lines.

**Where:** Terminal > Shift+right-click  
**Palette:** *Copy clean*, *Copy as one paragraph*  
**Help link:** `help:copy-clean`

### Paste guard

Pasting several lines into a program that runs each line at once (cmd, Windows PowerShell 5) asks first and shows what will run.

How to use:

1. Check the lines, then Paste or Cancel (Esc).
2. "Don't ask me again" turns it off (see Troubleshooting to turn it back on).
3. Claude Code is not affected; pasted control characters are always removed.

**Where:** Dialog on paste  
**Help link:** `help:paste-guard`

### Fast scroll

Shift + mouse wheel (or Alt + wheel) scrolls about 10 lines per notch.

How to use:

1. Hold Shift and turn the wheel. Programs with mouse mode on (vim, htop) get the wheel themselves.

**Where:** Terminal  
**Shortcut:** `Shift+wheel`, `Alt+wheel`  
**Help link:** `help:fast-scroll`

### Smooth wheel scrolling

How the terminal glides when you scroll. Off reacts fastest.

How to use:

1. Settings > Terminal > Smooth wheel scrolling (Off, Smooth, Extra smooth).

**Where:** Settings > Terminal  
**Setting:** `smoothScrollMs`  
**Help link:** `help:smooth-scroll`

### Renderer and GPU

WebGL (default) draws box lines and powerline arrows exactly; DOM uses 40 to 90 MB less memory. GPU rendering is off by default.

How to use:

1. Settings > Terminal > Renderer. New sessions use it; reopen the window for all of them.
2. The three sessions used last keep their graphics ready. A window that is out of sight for a minute gives all of it back.
3. "engine.gpu": true, or Settings > Preview > Smooth pages, draws with the graphics card (about 190 MB more). Pages scroll smoothly then.

**Where:** Settings > Terminal  
**Setting:** `engine.renderer`, `engine.gpu`  
**Help link:** `help:renderer`

### Cursor, history and exit behaviour

Lines of history kept per session, and whether a session closes when its program ends.

How to use:

1. Settings > Terminal: History kept per session (more lines = more memory), Close a session when its program ends.
2. Cursor shape and blink are on the Style page: Settings > Appearance.

**Where:** Settings > Terminal  
**Setting:** `cursor.style`, `cursor.blink`, `scrollback`, `closeOnExit`  
**Help link:** `help:terminal-options`

### Icons in styled prompts

Prompts such as Oh My Posh, Starship and Powerlevel10k show their icons without installing a Nerd Font. Your letters stay in your own font.

How to use:

1. Nothing to do. The symbols come with Chilli (Symbols Nerd Font) and are used only where your font has none.
2. A session without such a symbol never loads them.

**Where:** Every terminal  
**Help link:** `help:prompt-symbols`

### Themes and accent colour

25 built-in themes (dark and light, including Chilli Brand in the logo's colours) and an accent colour, chosen on the Style page with a sample terminal that changes at once.

How to use:

1. Settings > Appearance: click a theme, then an accent colour (or "Theme" for its own).
2. Palette: type "Theme:" to switch quickly.
3. Own theme: "themes": {"mine": {"background": "#101010", "foreground": "#eeeeee", "cursor": "#ff9a55", ...}} and "theme": "mine".

**Where:** Settings > Appearance  
**Setting:** `theme`, `themes`, `accent`  
**Palette:** *Theme: **  
**Help link:** `help:themes`

### Prompt styles

A nicer shell prompt with nothing to set up: Clean (folder and branch), Arrows (coloured segments with the last result), Two lines (also the Node version and the time) or Blocks (the same in coloured blocks from both ends of the line).

How to use:

1. Settings > Appearance > Prompt, or chilli-cli ui set prompt.style twolines, or "prompt": {"style": "clean"} in config.json. Arrows is the default; Off brings back the plain prompt.
2. It counts for new shells: zsh and bash on a Mac, PowerShell on Windows. fish and cmd keep their own prompt.
3. A prompt you set up yourself (a theme, Oh My Posh, Starship, Powerlevel10k, Pure) stays as it is, and no file of yours is changed.
4. The branch is read from the repository as text, without running git. Counts of changed files are not shown.
5. Arrows, Blocks and the branch sign use symbol characters of Nerd Fonts.

**Where:** Settings > Appearance  
**Setting:** `prompt.style`  
**Help link:** `help:prompt-style`

### Ready-made looks and Surprise me

One click sets theme, accent, font, spacing and cursor together. Undo takes every change back.

How to use:

1. Settings > Appearance: click Clean, Neon, Paper, Forest night, Retro amber, Chilli, Aurora, Synthwave or Phosphor.
2. A look sets the colour fade and the retro screen too; dimmed panes stay as you chose.
3. "Surprise me" mixes a new readable look. "Undo" goes back one step at a time.
4. "Back to normal" takes back theme, accent, text and cursor. Your own themes and folder looks stay.
5. Agents: "chilli-cli ui set look paper", "chilli-cli ui action styleUndo", "chilli-cli ui action surpriseLook".

**Where:** Settings > Appearance  
**Help link:** `help:looks`

### Effects

Dim the panes you are not in, a soft colour fade, or a retro screen. Each is off until you switch it on.

How to use:

1. Settings > Appearance > Effects.
2. Retro screen stays off while your computer asks for less motion.
3. Agents: "chilli-cli ui set effects.panes true".

**Where:** Settings > Appearance  
**Setting:** `effects.panes`, `effects.fade`, `effects.retro`  
**Help link:** `help:effects`

### Moods and backgrounds

Change the whole feeling of Chilli in one click: colours, text and a background, such as northern lights, a city at night or rain. Or use a picture of yours. Chilli fades it until text stays readable.

How to use:

1. Settings > Appearance > Moods: click one. Undo at the top takes it back.
2. Background changes only the picture: nine that Chilli draws itself, without a download, or your own.
3. Ask Claude: "make Chilli feel like a rainy evening" or "make a picture of a forest and use it as my background".
4. Your own: "Choose picture…" (PNG, JPEG or WebP, at most 10 MB and 24 million pixels).
5. Chilli keeps one copy in its own folder. Removing the picture deletes that copy, not your file.
6. When an agent changed your picture, Bring back shows yours again. Agents cannot delete it.
7. Agents: "chilli-cli ui set mood rain", "chilli-cli ui set background city", "chilli-cli ui background FILE".

**Where:** Settings > Appearance  
**Setting:** `scene`  
**Help link:** `help:background`

### Day and night

A light and a dark theme that follow the system's setting while Chilli runs. Off until you switch it on.

How to use:

1. Settings > Appearance > Day and night.
2. Choosing a theme by hand switches it off.

**Where:** Settings > Appearance  
**Setting:** `daynight.on`, `daynight.light`, `daynight.dark`  
**Help link:** `help:daynight`

### Your own themes and theme files

Pick every colour yourself, with a plain warning when text is hard to read. Import theme files of iTerm2, Ghostty and other terminals, and save a look as a small file.

How to use:

1. Settings > Appearance > Your own themes: "Make a theme", then Change, Copy or Delete.
2. "Import theme…" reads .itermcolors, JSON colour schemes, Ghostty theme files and Chilli looks. Only colours, font, spacing and cursor are read.
3. "Save this look…" writes a .chilli-look.json file for someone else.

**Where:** Settings > Appearance  
**Help link:** `help:own-themes`

### A look for a folder or launcher

Its own theme or accent for one folder or launcher, for example red for a live server. Its sessions show a stripe in that colour. Off until you set one.

How to use:

1. Settings > Appearance > Folders and launchers.
2. Or in config.json: "folderLooks": [{"folder": "~/live", "accent": "#ff6b5e"}].
3. They are your warning signs: agents can read them, but cannot change or remove them.

**Where:** Settings > Appearance  
**Setting:** `folderLooks`  
**Help link:** `help:folder-looks`

### Fonts and text size

Terminal font, size, weight, line height and letter spacing.

How to use:

1. Settings > Appearance > Text and cursor.

**Where:** Settings > Appearance  
**Setting:** `font.family`, `font.size`, `font.lineHeight`, `font.letterSpacing`, `font.weight`  
**Help link:** `help:fonts`

### Memory panel

This computer (processor, memory, swap, disks, battery) and what uses it: Chilli's parts and each session with every program it started. Free memory and clear background history.

How to use:

1. Click the memory chip in the status bar. Click a session row to go to it.
2. While the panel is open the numbers are read again every 2 seconds. A session's processor number is its share of the whole computer. Network drives are never looked at.
3. When the computer is nearly out of memory, one notice names the session that uses the most. Chilli never closes anything by itself. Switch: Settings > Notifications.
4. "Free memory" moves idle memory out of RAM (nothing is closed). "Clear background history" drops the scrollback of other sessions.
5. If GPU rendering is on and heavy, a button turns it off.

**Where:** Status bar memory chip  
**Setting:** `engine.gpu`  
**Help link:** `help:memory`

### System numbers and info card

chilli-cli system gives agents and scripts the numbers of the memory panel. chilli-cli info prints a card about this computer.

How to use:

1. chilli-cli system [--json]: processor, memory, swap, disks, battery, and memory and processor use of each session by its number. No names, titles or folders.
2. It works only while "Let an agent control the window" and "Let an agent see system usage" are on. Both are on from the start.
3. chilli-cli info: system, processor, graphics, memory and disks, uptime, shell and theme. Add --name to show your user and computer name. NO_COLOR turns the colours off.

**Where:** Command line; Settings > System  
**Setting:** `agent.uiSystem`  
**Help link:** `help:system-info`

### Terminal size chip

The status bar shows the columns x rows of the focused pane, so you know what a program sees.

How to use:

1. Nothing to do: it updates when you resize the window, a split or the text size.

**Where:** Status bar  
**Help link:** `help:size-chip`

### Folder tracking

PowerShell tells Chilli its current folder, so session names, the file explorer and relative paths follow you.

How to use:

1. Nothing to do in PowerShell. The folder chip in the status bar opens it in Windows Explorer.

**Where:** Status bar folder chip  
**Help link:** `help:folder-tracking`

## Safety & privacy

### Let an agent control the window

Claude and other agents in Chilli can see the window (sessions, tabs, splits, panels), change settings, use buttons and menus, and split, move, rename, group and close panes. On from the start; you can switch it off.

How to use:

1. Claude sessions started by Chilli know the command chilli-cli. Ask in plain words: "show me what runs in the other sessions", "put the tests in a split on the right", "make the text bigger".
2. "Agent access" in the status bar shows what agents may do. Click it to switch single parts, or turn everything off. Off stays off, also after a restart.
3. "agent": {"uiControl": false} in config.json keeps it off for good.
4. Ask a Claude session for a launcher or a watcher: it shows you the launcher, or opens the watcher form filled in. Nothing is added or started until you click. What a watcher may decide, its sessions, hours and never-allowed list are set by you only. At most 3 suggestions in 10 minutes; a watcher cannot make one.
5. Settings: chilli-cli ui settings lists every one with its value and the steps to change it by hand. chilli-cli ui set KEY VALUE changes it. chilli-cli ui action settings KEY opens the page at that setting, also for those only you may change.
6. Only you: the agent switches themselves, the phone link, other machines, closing a running session, the questions before closing and pasting. Limits: 30 actions a minute, 20 new sessions an hour. Every call is logged without names, paths or content (logs\ui-agent-audit.log).

**Where:** Settings > System; status bar chip  
**Setting:** `agent.uiControl`  
**Palette:** *Let an agent control the window: on*, *Let an agent control the window: off*  
**Help link:** `help:ui-agent`

### Manager mode: one session drives others

A Claude session can read other sessions, type into them and start new ones when you ask for it. Each has its own switch. Saying Yes to permission questions is off and only for a watcher you start.

How to use:

1. Settings > System: "Let an agent type into sessions" and "Let an agent read what is in sessions" are on from the start (terminal text can contain secrets; common ones are hidden). "Let an agent answer permission questions" is off: an agent could approve actions without you seeing them. Each needs "Let an agent control the window".
2. A session can never type into or approve itself; only programs inside a Chilli session can use these. Answers only Claude's tool questions, only the plain Yes or No, never "don't ask again", passwords, logins or folder trust. You get a pop-up for every answer.
3. Typing waits while a session asks something, is busy or you are typing. Limits: 10 typings a minute, 20 answers an hour, 120 reads an hour. Logged without the text (logs\ui-agent-audit.log).
4. "Agent access" in the status bar shows what is on and switches each part; "Turn all agent access off" is there too.

**Where:** Settings > System; status bar chip  
**Setting:** `agent.uiType`, `agent.uiAnswer`, `agent.uiRead`  
**Help link:** `help:ui-manager`

### Watcher: one Claude session steers the others

You start one Claude session as a watcher with a written brief (goal, done when, rules). Only that session may steer the sessions in its scope, answer their permission questions within a policy and report back. It stops at the limits you set.

How to use:

1. Settings > System > "Start watcher..." or the palette "Start watcher". Pick a template, write the brief, choose the scope, the folders and what it may decide: only reports (the default: every yes needs your click, it cannot type tasks), allows safe steps (says yes by itself to listed reads, tests and edits; not perfect; changed code runs only after your click), works on its own (never waits for you: every other question is answered No and listed for you), or allows almost everything (best effort, not a security wall).
2. The never-allowed list (push, deploy, publish, secrets, deleting outside the project ...) applies at every level. Other questions come to you in the "Needs you" list.
3. A change of a file that decides what runs (package.json, scripts, build and test settings, git hooks, CI, editor tasks) never gets a yes by itself. The last two do run tests on code the agent changed, with your rights on this PC: that limits accidents and simple tricks, it is not a sandbox. Use a project you have a copy of.
4. The Watcher chip opens the panel: state, limits, the action log (no text), Pause, Resume, +2 hours, Stop. Typing stop in its session or closing it also stops it.
5. Works on its own: write a task list (task | done when), choose how many workers may run at once, up to 72 hours. It continues by itself after a usage pause and stops when the list is finished. Look at "Needs you" in the title bar afterwards.
6. After a restart a watcher has no powers until you click Resume in the panel; it then goes on with its saved task list.
7. It pauses by itself on loops, no progress for 30 minutes, a stuck worker, or Claude usage at 85%. The final summary is saved in %LOCALAPPDATA%\Chilli\watchers.
8. Palette "Save the current prompt as a test sample": saves a real Claude question (secrets masked) so the tests can learn it.

**Where:** Settings > System (Start watcher...); status bar (Watcher chip)  
**Palette:** *Start watcher*, *Watcher panel*, *Save the current prompt as a test sample*  
**Help link:** `help:ui-watcher`

### Let an agent see the window

Claude may take a screenshot of the Chilli window. It sees everything visible, including terminal text and files. On from the start, with its own switch; needs the control switch too.

How to use:

1. Settings > System > "Let an agent see the window (screenshots)", or "Agent access" in the status bar. Off stays off, also after a restart.
2. Screenshot files are private to you and deleted after 10 minutes and when the window closes.

**Where:** Settings > System  
**Setting:** `agent.uiScreenshot`  
**Help link:** `help:ui-agent-screenshot`

### Preview privacy and blocking

The preview runs in its own private profile and only opens local addresses; everything else is blocked or offered to your browser.

How to use:

1. Its own private profile: no cookies, logins, cache or storage from Chilli or your browsers, nothing kept after closing unless you turn on Stay signed in.
2. Other websites, LAN addresses, 0.0.0.0, network shares and tricky address forms are refused; links, redirects and new windows to them show "Open in your browser" with the real address.
3. Files that a local page takes from other sites load as in any browser, but nothing from your own network. … > Files from other sites, or Settings > Preview, blocks them; the page then shows how many were blocked.
4. Downloads, camera, microphone, location, notifications, sign-in prompts, extensions and DevTools are off; the page cannot talk to Chilli.
5. A self-signed local HTTPS certificate can be trusted for the session after a confirm; nothing is accepted silently.
6. Extra local hosts: add them to preview.allowHosts in config.json.

**Where:** Preview pane, … menu; Settings > Preview  
**Setting:** `preview.allowHosts`, `preview.devtools`  
**Help link:** `help:preview-privacy`

### Local paths only

Folders and files on network shares or device names are never opened, listed or followed, so a program cannot make Chilli contact another computer.

How to use:

1. Nothing to do: it is always on.

**Where:** Everywhere  
**Help link:** `help:local-paths`

### Git only in folders you allow

Chilli runs git only in a repository you allowed with a click. No agent, command line or settings file can allow it. There, the hooks, filters and network access of the repository stay off.

How to use:

1. Open the file explorer, choose Changes and press "Show changes for this folder" if you trust the folder.
2. A copy, a replaced folder or a repository below or beside it asks again.
3. To take it back: Settings > Git folders > Remove.
4. A repository that encrypts files with its own filter (git-crypt) can show files as changed that are not: use git in the terminal there.
5. A watcher needs git to see whether code changed since you approved it. In a folder you have not allowed it asks you instead.

**Where:** File explorer > Changes; Settings > Git folders  
**Help link:** `help:safe-git`

### Secrets masked in the activity view

Tokens, keys, passwords and bearer values are hidden in what the activity view shows, searches and copies.

How to use:

1. Tick "Show secrets" only when you need to see them; it is off again after a restart.

**Where:** Activity  
**Help link:** `help:secrets-masked`

### Clean titles and pasted text

Tab titles, folders and notifications drop invisible and right-to-left characters; pasted text loses control characters.

How to use:

1. Nothing to do: always on.

**Where:** Everywhere  
**Help link:** `help:clean-text`

### Safe settings and state files

Chilli's own files are written through a temporary file with a .bak copy; a typo in config.json keeps the last good settings.

How to use:

1. If Chilli says your config has an error, fix the file; until then it uses config.json.bak.

**Where:** %APPDATA%\Chilli  
**Help link:** `help:safe-files`

### Separate test profile *(config / command line only)*

CHILLI_PROFILE=<name> runs a second, fully separate Chilli (own window lock, session host, pipes and data folder); CHILLI_DATA_DIR picks the folder.

How to use:

1. powershell -NoProfile -File scripts\test-instance.ps1 (profile "test"); -Stop ends it.

**Where:** Environment variables  
**Help link:** `help:test-profile`

### Advanced engine switches *(config / command line only)*

"engine.devtools": true turns on the browser developer tools; "engine.extraFlags" passes extra WebView2 switches. Both off by default.

How to use:

1. Edit config.json and reopen the window. Remove the keys to go back.

**Where:** config.json only  
**Setting:** `engine.devtools`, `engine.extraFlags`  
**Help link:** `help:advanced-engine`

### Launcher Claude options allow-list

Launchers may use --model <name>, --permission-mode default|acceptEdits|plan, --resume, --continue, --add-dir "<folder>" (up to 8) and --dangerously-skip-permissions (after "I understand"). The last two only in your own launchers. Nothing else starts.

How to use:

1. When it happens a red toast says "Launcher not started: ..." with the reason; the launcher editor shows the same reason under Claude options.
2. Fix it in Settings > Launchers: remove the refused option. Options you need every time can go in config.json "claude.args" (not affected by this list).
3. --add-dir: a full local folder that exists (no \\server, no relative path, no . or .., no quotes or & | < > ^ % ! ; $ `). A folder with spaces goes in double quotes: --add-dir "C:\my work". Checked again when the session starts.
4. --dangerously-skip-permissions: Claude will run commands and edit files without asking you. Only use in folders you trust. The launcher editor shows this warning and an "I understand" box. Ticking it seals that launcher to this Windows account (DPAPI); any change to its name, type, folder or options clears it, and a launcher copied from elsewhere has no valid seal (toast: This launcher changed: tick I understand again).
5. Sessions that skip permissions show a red "skips permissions" badge on the session and in the status bar (the tooltip lists the extra folders); each start is written to logs\launcher-audit.log (launcher name, options, folders; never your messages).
6. Safer than skipping permissions: switch modes inside the session (Shift+Tab: accept edits or plan), or use --permission-mode acceptEdits, or run Claude in an isolated sandbox or VM. Anything that runs as you could still start a sealed launcher.
7. A first message (launcher, or --prompt on the command line) is never put on a command line: Chilli types it into the session as one paste once Claude has started there, so quotes, & | < > ^ %, a leading dash, line breaks and any language are fine. Only control characters are refused. If Claude does not start within 2 minutes, nothing is typed and a toast says so.

**Where:** Settings > Launchers  
**Setting:** `claude.args`  
**Help link:** `help:launcher-allowlist`

## Settings

### Search in Settings

Finds a setting on any page. The choice you click opens on its page.

How to use:

1. Open Settings and type a word in the field at the top. Enter opens the first result.
2. Rarely used pages are under More, and rarely used choices under More options.

**Where:** Settings  
**Help link:** `help:settings-search`

### Settings page

Appearance, Terminal, Layout & size, Notifications, Launchers, System, Help, Shortcuts and About.

How to use:

1. Press the shortcut or the gear at the top right, next to the bell.
2. Changes are stored on top of config.json; your file is never rewritten.

**Where:** Title bar, right  
**Shortcut:** `Ctrl+,`  
**Palette:** *Settings*  
**Help link:** `help:settings`

### config.json

%APPDATA%\Chilli\config.json holds every option; created on first run.

How to use:

1. Palette "Open config.json" (or Settings > About) opens it in your editor.
2. Palette "Reload settings" applies your edits without restarting.
3. Settings > About > "Reset appearance to defaults" clears what the settings page stored.

**Where:** Settings > About; palette  
**Palette:** *Open config.json*, *Reload settings*  
**Help link:** `help:config-file`

### Open with Chilli in Windows Explorer

Adds "Open with Chilli" to the right-click menu of folders; it opens a shell there. Only your own account is changed.

How to use:

1. Settings > System > Open with Chilli in Windows Explorer. Windows 11 shows it under "Show more options".

**Where:** Settings > System  
**Help link:** `help:explorer-menu`

### Change a shortcut

Every shortcut can be changed under "keys" in config.json. Settings > Shortcuts and Help > Shortcuts show the live list.

How to use:

1. Add for example "keys": {"help": "ctrl+shift+h"} to config.json, then palette > Reload settings.
2. An empty value turns a shortcut off. Names are listed in Help > Shortcuts.

**Where:** config.json; Settings > Shortcuts  
**Setting:** `keys`  
**Help link:** `help:remap-keys`

### About Chilli

Chilli Terminal, version and author.

How to use:

1. Settings > About.

**Where:** Settings > About  
**Help link:** `help:about`

## Shortcuts

### Shortcuts cheat sheet

Every shortcut from the live key map, including the ones you changed in config.json, plus the fixed keys.

How to use:

1. Open Help and pick "Shortcuts", or run "Help: shortcuts" from the palette.

**Where:** Help > Shortcuts  
**Help link:** `help:cheatsheet`

### Command line *(config / command line only)*

Start sessions or run window actions from a terminal or script with chilli.cmd (or bin\Chilli.exe).

How to use:

1. chilli.cmd --claude --cwd "C:\code\app" --name "app" --prompt "Review my last commit"  (Claude session)
2. chilli.cmd --cwd "C:\code\app"  (shell)         chilli.cmd notes.md  (open in the viewer)
3. Add --split right or --split down to open that session as a split of the focused pane (any other value: a normal session and a message).
4. chilli.cmd --action NAME runs a window action: any shortcut name (palette, settings, zen ...), help, help:<id>, settings:<section>, theme:<name>, group:<name>, open:<path>, bell, memPanel, memFree, notify-test, cardMenu, closeOverlays, closeAllTabs, quitAll, chat, activity.

**Where:** Command line  
**Help link:** `help:command-line`

## Troubleshooting & rollback

### Update Chilli

See every version and install a new one with one click. Your sessions keep running.

How to use:

1. The newest version is downloaded and checked in the background. Then "Restart to update to ..." appears in the status bar: click it when it suits you. Nothing restarts by itself.
2. Without the download ahead of time, "Update to ..." appears instead: click it, then "Restart and update". Turn the download off in Settings > Updates ("updates": {"ahead": false}). It also waits on a metered connection.
3. If Scoop looks after Chilli, or Chilli may not write into its folder, Settings > Updates shows the command to update instead.
4. Settings > Updates lists every version with its notes. You can also go back to an older one there.
5. Chilli asks GitHub once a day. Turn that off in Settings > Updates ("updates": {"check": false}).
6. On a Mac the app has to be in a folder you may write to, such as Applications. If Chilli says that the part keeping your sessions running was started from the app itself, choose "Quit and End All Sessions" once, open Chilli again and update.
7. "Finish update" in the status bar means the background part is still the older version. Click it to see which sessions a restart would end; you can also wait until you have closed them all.
8. A copy you unpacked yourself is not replaced: the update installs Chilli for your Windows account and opens that one.

**Where:** Settings > Updates; status bar  
**Setting:** `updates.check`, `updates.ahead`  
**Help link:** `help:update`

### Bring back "Close?" and "Paste?" questions

If you ticked "Don't ask me again", you can turn the question back on.

How to use:

1. Settings > Terminal: "Ask before closing a session" and "Ask before pasting several lines".
2. "Ask again" here turns both back on.

**Where:** Settings > Terminal  
**Help link:** `help:reset-confirmations`

### Problem report

Facts about Chilli and its last errors as text, to paste where you report a problem.

How to use:

1. Settings > About > Problem report. You see the text first; Copy puts it on the clipboard. Chilli sends nothing.
2. It has the versions, the memory and the kinds of errors with their places in Chilli's code. It has no text of your sessions, no paths and no names.
3. Chilli keeps the errors in logs\errors.log in its local data folder, at most 256 KB.

**Where:** Settings > About  
**Help link:** `help:problem-report`

### Background part restarted

If the background part that runs your sessions (the session host) stops, the window reconnects and starts lost sessions again in the same place; Claude sessions resume.

How to use:

1. Nothing to do; a message says how many sessions were restarted.

**Where:** Automatic  
**Help link:** `help:host-restart`

### A shortcut does nothing

Shortcuts can be taken by the program in the terminal or changed in config.json.

How to use:

1. Check Help > Shortcuts for the current key (yours may be changed).
2. Pane keys only work inside a split; Ctrl+B goes to Claude in a Claude session; F1 goes to full-screen programs.
3. After editing config.json use palette > Reload settings.

**Where:** Help > Shortcuts  
**Help link:** `help:nothing-happens`

### Small windows

Below ~820 px panels open as overlays; below ~600 px of terminal width split panes stack; status chips hide in narrow windows.

How to use:

1. Close the viewer or explorer (x) to get the terminal back, or make the window wider.

**Where:** Automatic  
**Help link:** `help:narrow-window`

### Go back to an older Chilli

Each build sits in its own folder. Close the window (sessions keep running) and start the older Chilli.exe; nothing in your sessions is lost.

How to use:

1. Keep the folder of the old version until you are happy with the new one; start its Chilli.exe to go back.
2. Older builds ignore newer settings (tab strip bottom/right becomes left, a saved zoom is forgotten).

**Where:** The old version's folder  
**Help link:** `help:rollback`

### Measure memory *(config / command line only)*

scripts\measure-ram.ps1 shows the private memory of each Chilli process, to compare settings.

How to use:

1. powershell -NoProfile -File scripts\measure-ram.ps1 -ExePath bin\Chilli.exe

**Where:** scripts folder  
**Help link:** `help:measure-ram`

## All shortcuts

| Shortcut | Action | `keys` name |
|---|---|---|
| `Ctrl+Shift+T` | New shell | `newTab` |
| `Ctrl+Shift+L` | New Claude session | `newClaudeTab` |
| `Ctrl+Shift+W` | Close session / focused pane | `closeTab` |
| `Ctrl+Tab` | Next session | `nextTab` |
| `Ctrl+Shift+Tab` | Previous session | `prevTab` |
| `Ctrl+Shift+P` | Command palette | `palette` |
| `Ctrl+P` | Quick open (go to file) | `quickOpen` |
| `Ctrl+Shift+F` | Find in terminal | `find` |
| `Ctrl+Shift+C` | Copy selection | `copy` |
| `Ctrl+Shift+V` | Paste | `paste` |
| `Ctrl+G` | Rich input box | `richInput` |
| `Ctrl+B` | Sessions panel | `toggleSidebar` |
| `Ctrl+Shift+E` | File explorer | `toggleExplorer` |
| `Ctrl+=` | Bigger text and panels | `zoomIn` |
| `Ctrl+-` | Smaller text and panels | `zoomOut` |
| `Ctrl+0` | Reset size | `zoomReset` |
| `Ctrl+,` | Settings | `settings` |
| `Ctrl+\` | Zen mode | `zen` |
| `Ctrl+Shift+J` | Next session that needs you | `nextAsking` |
| `Ctrl+Shift+Y` | Needs you list | `needsYou` |
| `Ctrl+Shift+D` | Split right | `splitRight` |
| `Ctrl+Shift+O` | Split down | `splitDown` |
| `Ctrl+Shift+Z` | Zoom pane / show all | `paneZoom` |
| `Alt+Shift+Left` | Focus pane left | `paneFocusLeft` |
| `Alt+Shift+Right` | Focus pane right | `paneFocusRight` |
| `Alt+Shift+Up` | Focus pane above | `paneFocusUp` |
| `Alt+Shift+Down` | Focus pane below | `paneFocusDown` |
| `Ctrl+Alt+Left` | Focus pane left (alt) | `paneFocusLeftAlt` |
| `Ctrl+Alt+Right` | Focus pane right (alt) | `paneFocusRightAlt` |
| `Ctrl+Alt+Up` | Focus pane above (alt) | `paneFocusUpAlt` |
| `Ctrl+Alt+Down` | Focus pane below (alt) | `paneFocusDownAlt` |
| `Ctrl+Alt+Shift+Left` | Pane smaller (left) | `paneResizeLeft` |
| `Ctrl+Alt+Shift+Right` | Pane bigger (right) | `paneResizeRight` |
| `Ctrl+Alt+Shift+Up` | Pane smaller (up) | `paneResizeUp` |
| `Ctrl+Alt+Shift+Down` | Pane bigger (down) | `paneResizeDown` |
| `Ctrl+Shift+A` | Activity | `activity` |
| `F1` | Help: features | `help` |

Fixed keys (cannot be changed):

| Key | Action |
|---|---|
| `Shift+Enter` | New line in Claude's prompt |
| `Ctrl+B (Claude session)` | Goes to Claude (run in background) |
| `Ctrl+C with a selection` | Copy |
| `Ctrl+V` | Paste (text, files, image) |
| `Right-click` | Copy selection, or paste |
| `Shift+wheel / Alt+wheel` | Fast scroll |
| `Click a link` | Open it (Ctrl+click while a program uses the mouse) |
| `Middle-click a session` | Close it (asks first) |
| `Double-click a session name` | Rename |
| `Editor: Ctrl+S` | Save |
| `Editor: Ctrl+Z / Ctrl+Y` | Undo / redo |
| `Editor: Ctrl+F, F3` | Find, next |
| `Editor: Ctrl+L` | Go to line |
| `Palette: Up / Down, Enter, Esc` | Move, run, close |
| `Rich input: Ctrl+Enter` | Send |
| `Viewer: Ctrl+W` | Close the active viewer tab |
| `Viewer: middle-click a tab` | Close that tab |

Pane focus, resize and zoom keys only act inside a split; elsewhere they reach your program. `F1` goes to full-screen programs (htop, mc, vim) while they run.

## What's new

### 1.9.0 (2026-12-30)

- Chat: instructions are taken out of the thoughts of a model, and a short greeting is answered at once.
- Chat: write a link and the model reads the page, also PDF files and public posts of social sites.
- Chat: attach or drop PDF, Word, Excel, PowerPoint and more. Chilli reads them on your computer.
- Chat: see how full the context is, and Compact a long chat to go on. The settings have a new look, and the list of chats can be hidden.
- Chat: web search understands later questions such as "and how much is it?" and reads the best pages found.
- Phone: read and continue your chats with local models, also with files, Compact and settings. Turn it on in Settings > Phone.
- Browser: watch your agent work, with a chilli cursor, its steps below the page and Pause. It can hand the page to you for a sign-in, and asks before it buys, deletes or sends something.
- Models: Chilli finds the models that are on this computer, wherever they are, and you can add a whole folder.
- Chat: a local model knows the date and the time.
- Launchers can start by themselves: every day, on chosen days or every few hours. Settings > Launchers.
- Fixed: messages and answers from the phone always reach Claude, and reopened sessions can use API keys again.

### 1.8.0 (2026-12-29)

- Moods: change colours, text and background in one click, or ask Claude: "make Chilli feel like a rainy evening". Settings > Appearance.
- Chat with a local model: ask a built-in model something without an agent. + menu or Home.
- Every chat has its own settings, and you can save them as presets: thinking, longest answer, creativity, instructions and more.
- Chats have cards below your sessions. Attach text files, change a question, search, export and import.
- Settings > Keep awake: keep the screen on too, and let agents go on with the lid closed.
- API keys: save the keys of Coolify, PostHog and others in Settings. Agents use them without seeing them, and you are asked first.
- Ask Claude to set up an API key, for example for Umami: a box opens with everything filled in, and you only paste the key.
- The chat can search the web without a key, or with your own Tavily, Brave or SearXNG, and use your own service, such as OpenRouter or Ollama.
- Quick notes: a note button in the title bar and a shortcut. Notes save themselves and can be brought back after you delete them.
- Long Claude chats need much less memory while the Activity panel is open.
- Less memory: graphics of hidden sessions and an unused engine for local models are given back.
- Built-in local models: download a model or add a .gguf file, and start Claude Code or OpenCode with it. You see its size and if it runs well on your computer.
- Switch the local model in a running session: click its name in the status bar.
- Home: click the Chilli logo for your open sessions, recent folders and local models.
- Phone: read the whole chat, open pictures, and type in shells if you turn it on.
- Pictures like in a gallery: next, zoom and a full view. Previews stay off the input line.
- All git projects in a folder: Changes shows each with its branch.
- Panels keep their size, and each session has its own.
- A nicer prompt from the start: new shells show folder, git branch and the last result as coloured arrows. Settings > Appearance > Prompt style has more, also the new Blocks and Off.
- Another Claude account in one step: + menu, Claude with another account…
- Launchers have a Choose… button for folders.
- Agents can change more settings for you, and tell you the steps to do it by hand.
- Agents can suggest a launcher or a watcher. You see it in the window, and nothing is added or started until you click.

### 1.7.0 (2026-12-28)

- The Mac version caught up: updates in the app, the browser with everything agents can do in it, notifications with sound, and "Open with Chilli" in Finder.
- Text starts at the bottom and grows upwards, as in a chat. Settings > Terminal has the choice.
- Settings are tidier: a search field finds every setting, and rarely used ones are folded away.
- Updates are ready when you are: a new version is downloaded in the background, and one click on Restart to update installs it. Your sessions keep running.
- Style page: nine ready-made looks, your own themes, day and night, a background picture, effects, and a look for each project.
- Prompt styles for shells: clean, arrows or two lines with folder, git branch and the result of the last command.
- The memory panel shows this computer too. chilli-cli system and chilli-cli info show it in a terminal.
- Two accounts side by side: a launcher can have its own account for Claude Code or Codex.
- Codex conversations come back after a restart, and the status bar shows the usage limits of Codex.
- Copy clean from a terminal, and ask about lines of a change in the git view.
- Preview: every session has its own. It opens any website, and tabs come back.
- Preview: pick a part of a page, write a question and send it to Claude, with a picture.
- Preview: agents can open and check a page, click and type in it. One switch, off until you allow it.
- Mac: Chilli can be the default terminal. It asks before it runs a file or connects.
- More reliable: busy sessions do not get stuck, and the window loads again by itself after a crash of the page.

### 1.6.0 (2026-12-24)

- Updates in the app: Settings > Updates lists every version with its notes and downloads. One click installs a new one and restarts the window; your sessions keep running.
- Git view: commits with a graph, what each one changed, the history of a file and who changed each line.
- Renaming a Claude session in Chilli renames it in Claude too, and the other way round.
- Phone: a Claude session opens as a chat. Write, speak, add photos and files. Every session has its own link. Connect with one button.
- Phone password: every phone needs it on top of the code, and again after 5 minutes away.
- Message box: Attach and Speak, the voice input of your system.
- Phone: pictures show in the chat; uploads go on after the connection dropped.
- Removed: the card While you were away. It read long conversations again and again and used a lot of memory.
- The menu for the look of the session list has icons and opens beside the list.

### 1.5.0 (2026-12-23)

- Needs you: one list with every session that waits for you. Read the whole question, answer Claude with one click, or open the session. It is in the title bar.
- Works with more agents: Claude Code, Codex, OpenCode and your own command show working, waiting or finished. Codex and OpenCode have not been checked live yet.
- While you were away: what each session did, which files changed and whether tests really ran. Keep awake stops the PC from sleeping while sessions work.
- Task queue: line up tasks for a session. Each goes out when the session is idle, never into a question. You can also let a session continue after a usage limit ends.
- Phone access from any network, without an account. Encrypted between phone and PC, off by default, and a new phone can only look.
- My machines: terminals and files on your own servers and laptops over SSH. Whole machine or only the folders you pick, one key with a passphrase per machine. Agents and the phone cannot use them through Chilli.
- Start page and Setup program: choose a folder and an agent. If an agent is not installed you see its maker's command instead of an error.
- Links open with one click: localhost pages in Chilli, other addresses in your browser. The preview can stay signed in, if you turn that on.
- Agent access: a short label in the status bar. A click opens a menu with each switch; it no longer turns everything off at once.
- Watcher: it can answer real Claude questions within your rules, and has an unattended level that works without you.
- Safer: Chilli asks before it runs git in a folder you have not allowed yet, and a clicked .md file never starts another program.
- Clearer screens: one name for each thing, tooltips on every icon, menus that work with the keyboard, and a status bar that fits narrow windows.

### 1.4.2 (2026-12-23)

- Watcher (off by default): start ONE Claude tab with a written brief and it steers your other Claude sessions: gives them tasks, waits, reads the result and answers their tool questions within your rules. Settings > System > Start watcher.
- Three new switches in Settings > System: Claude may type into sessions, answer permission questions, read what is in sessions. One click on the orange chip turns everything off.
- Anything outside the watcher's rules comes to you as a box with Approve and Deny. Pushing, deploying, deleting outside the project, secret files and system changes are on the never-allowed list.
- A watcher stops by itself: time or action limit, loops, a stuck worker, high Claude usage, or when you type stop in its tab.

### 1.4.1 (2026-12-23)

- Smoother scrolling in busy Claude sessions.
- While you scroll, the output of other sessions pauses and catches up a moment (0.3 s) after you stop. The session you scroll keeps flowing while it sits at the bottom; less, vim and htop are never paused.
- A Claude spinner that only changes its icon no longer redraws the whole session list.

### 1.4.0 (2026-12-22)

- Let an agent control the window (off by default, Settings > System): chilli-cli ui reads the layout and splits, moves, renames, groups and opens files; an orange chip shows while it is on.
- A separate switch lets Claude take screenshots of the window.
- Input from chilli-cli is refused while a session shows a permission prompt, and for a session Claude created until you have clicked it.
- Every session knows its own number in CHILLI_SESSION_ID.

### 1.3.4 (2026-12-22)

- New sessions can open as a split next to the focused pane (Settings > Layout & size), or for one launch with chilli.cmd --split right|down.
- Claude's preview access is limited to localhost pages and folders you opened yourself; links to your browser are passed safely.
- Fixed: renaming tabs and groups. The rename box no longer closes by itself while a Claude session updates its title; Enter saves, Esc cancels, and a name you typed stays after a restart.
- Fixed: moving groups. Dragging a group (or a tab) is no longer cancelled by a Claude session updating the list, in every tab strip position.
- Clicks on the session list are no longer lost while it updates; double-click anywhere on a tab to rename it.
- The top and bottom tab strips stay where you scrolled them; they only jump to the active tab when you switch tabs.
- Phone page: bigger touch targets and notch-safe edges; the window and taskbar icon are sharp at every screen scale.

### 1.3.2 (2026-12-22)

- Launchers may use --add-dir "<folder>" (up to 8) and --dangerously-skip-permissions (after "I understand"); only your own launchers, never the command line, restores, workspaces or the phone.
- Sessions that skip permissions show a red badge on the tab and in the status bar, and each start is written to logs\launcher-audit.log.

### 1.3.1 (2026-12-21)

- The Chilli logo everywhere: app, taskbar and tray icons, title bar, About, help and the phone page.
- Chilli Brand theme in the logo's colours (Settings > Appearance).
- Clicking a folder path opens the explorer at that folder; a missing path says "Not found" with Copy path and Open parent folder; Shift+click reveals a path in Windows Explorer.
- Path links also work for wrapped lines, quoted paths with spaces, ~, .\ and ..\, file:/// and file(line,col).

### 1.3.0 (2026-12-21)

- The first message of a launcher or --prompt is typed into Claude once it runs, never put on a command line.
- Help inside the app: F1 or the ? button, with Try it, a live shortcuts sheet and a short tour.
- Localhost preview pane for your dev server (Ctrl+Shift+U), isolated, with console and network.
- chilli-cli: script your sessions (new, send, wait, capture).
- Encrypted workspaces and layout templates.
- Phone remote (off by default) through your own tunnel.
- Find highlights every match; Match case and Whole word.
- Viewer header shows only buttons that apply; its x closes all tabs, Ctrl+W closes one.
- Launchers with Claude options outside the allow-list no longer start (a toast says why).
- Toasts match the app look.

### 1.2.0 (2026-12-20)

- Activity: every command and tool call of a Claude session, live (Ctrl+Shift+A).
- Tab strip at the bottom or on the right (Settings > Layout & size).
- A zoomed split pane stays zoomed after reopening.
- Scripts open read-only with a "never runs it" banner.
- Safer Changes panel: a cloned repo cannot run its own programs.
- Settings > Terminal > Renderer (WebGL default again).
- Shift + mouse wheel scrolls fast again.

### 1.1.0 (2026-12-20)

- Built-in editor (pencil in the viewer, Ctrl+S).
- The viewer shows PDF, audio/video, CSV, JSON, zip and more.
- Live explorer updates; tabs can sit on top.
- Split panes (Ctrl+Shift+D / Ctrl+Shift+O).
- Jump to the session that needs you (Ctrl+Shift+J).
- Paste guard for multi-line paste into cmd and PowerShell 5.
- Reconnects and restarts sessions if the session host stops.

Full history: [CHANGELOG.md](../CHANGELOG.md).
