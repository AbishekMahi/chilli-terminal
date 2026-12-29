# Changelog

What changed for you in each version, newest first. Versions before 1.7.0 were not published.

## 1.9.0 - 2026-12-30

- **The chat reads pages:** write a link in your question and the model gets the text of the page, also of PDF files and public posts on sites such as X, Reddit, YouTube and Instagram. Chilli opens the page itself; only if it cannot read it, Jina AI gets the address. You see it before you send and can leave a link out.
- **Use the open page:** the paper clip in the chat attaches the text of the page you have open in the browser of Chilli, also one where you signed in.
- **Local chats on the phone:** read and continue your chats with local models from a paired phone: search, new chats, the model, files of up to 15 MB each, web search, answer length and creativity, change a question, stop. You also see how full the context is, and can compact a long chat. The model works on your computer. Off until you turn it on in Settings > Phone, and only a phone that may answer can write.
- **Chat: thoughts without instructions:** an ordinary question goes to the model as you wrote it. When the model also reads instructions, for example the ones you wrote for the chat, sentences about them are taken out of its thoughts and the rest stays. A short greeting is answered at once.
- **Watch agents use the browser:** a cursor with the chilli glides over the page, clicks, types, drags and scrolls, with a thin frame in the colour of your theme. It works for every agent. The pictures that the agent takes stay clean.
- **Steps and Pause:** below the page you read what the agent does now and what it did before. Pause gives you the page; until you click Continue no agent sees or uses the browser of that session.
- **An agent can ask you to take over:** for a sign-in, a captcha or a payment it hands the page to you and goes on when you click Done.
- **Agents test like a tester:** `chilli-cli preview audit` finds errors, failed requests, broken pictures, missing names and labels, and parts that stick out. Files that an agent downloads with a click now also arrive in ordinary tabs; other downloads stay blocked.
- **Chat: "How do I change the theme?"** is answered for Chilli first, also when you do not name it. Arrows and signs that a model writes as a formula are shown as such.
- **Every agent uses Chilli by itself:** Claude Code, Codex and OpenCode know the browser, the keys, the notes and the guide of Chilli from their first message, and look at a page they built before they say it is done. Nothing to set up.
- **Models: all that are on this computer.** Beside the usual folders, Chilli asks Spotlight on a Mac and takes a short look through your folders and drives on Windows. **Search this computer** looks in every folder and can be stopped, and **Add a folder…** takes all models in one. Files stay where they are.
- **How full the chat is:** below the message field you see how much of the context is used, such as "Context: 8.2k of 131k (6%)". A click opens the settings, where you change the size.
- **More files in the chat:** attach or drop PDF, Word, Excel, PowerPoint, OpenDocument, EPUB and RTF files, and CSV tables in the letters of older programs. Chilli reads them on your computer. Links to a PDF are read by Chilli itself too. On Windows a PDF that forbids printing or copying is not read.
- **Chat settings, redesigned:** choices beside each other instead of menus, a slider for creativity, presets as buttons, a switch for web search, and the values for experts under Fine tuning.
- **The list of chats can be hidden** with the button left of the chat's name, and stays that way. Importing a chat is now a button with words below the list.
- **Compact a chat:** the button beside it lets the model write a short summary of the older messages and read that instead, so a long chat can go on. You still see all messages, and the summary.
- **Better web search in the chat:** for a later question such as "and how much is it?" the model writes the search words itself, from what was said before. Chilli then opens up to 3 of the pages found and gives their best parts to the model, not only the short text of the search. Below the answer you see what was searched for. New chats can start with web search on.
- **Browser:** `chilli-cli preview text` also reads a part that is only a frame around others, and parts can be named `main`, `nav` or `form`. `preview fill` also takes a field and its text as two words, and a screenshot says when its pixels are not the points for a mouse click.
- **Chat knows the date:** a local model gets the date, the time and your system when a question needs them, and says when its knowledge may be old.
- **Browser on a Mac:** a click also works on links that cannot have the keyboard focus, and Back no longer waits on sites that only change what they show.
- **The cursor of an agent moves like a hand:** it glides in a light bow and shows its clicks; before, it jumped from place to place. It stays in sight while the agent thinks, and is there at once on a new page.
- **A glowing border** in the colour of your theme shows that an agent works in the page. It stays on while the agent thinks, and goes when you take the page.
- **Lists in the browser:** the chosen entry is set in one go, so a page that builds its list again gets the right one. The last button of an order, such as "Finish", is asked about too.
- **You are asked before it counts:** on websites an agent asks you before it clicks a button that buys, deletes, sends or gives access. One switch in Settings > Preview turns it off.
- **Fill from 1Password:** when an agent hands you a sign-in, one click fills it in from 1Password. The agent is never told the password.
- **Record what an agent does:** `chilli-cli preview video start --gif` makes a moving GIF for a pull request or a chat.
- **Tests that can be done again:** `chilli-cli preview steps start` keeps what the agent does as commands, and `preview run FILE` does them again. Passwords are never kept; there the page is handed to you.
- **Agents see small things:** they can take a picture of one part of the page and enlarge it, scroll to an element, and mark a whole paragraph with a triple click.
- **Launchers that start by themselves:** choose a time in Settings > Launchers, every day, on some days or every few hours, for example for a Claude session that tests your website each morning. Chilli must be open. Only you can set a time, and a launcher that skips permissions never starts without your click.
- **API keys with fewer questions:** the box that asks about a key now also offers Always everything: the project does whatever the key may do, also changes, without asking again. Settings > API keys takes it back.
- **Keys without questions:** one switch in Settings > API keys lets Claude and other agents use all your keys without asking, for example at night. Off until you turn it on.
- **Fixed on Windows:** a message from the phone to Claude could wait for ever with "Claude's field cannot be seen", and the Yes and No of a question could be missing.
- **Fixed on the phone:** the message field of a local chat cut a long model name, and the size of the context was missing until the first answer was complete.
- **Free phone address:** Chilli says from the start that Cloudflare can need some minutes, and that a new start begins the wait again.
- **Fixed:** the More row in the settings was hard to hit, and long group names of notes were cut.
- **Fixed:** after an update or a restart of the computer, reopened sessions could no longer use API keys, and agents could not split them. A session that lost its folder before this update needs to be opened new once.
- **Fixed on Windows:** a command with a key in the background, or started by a program that has ended, was refused. Works in sessions started after the update.
- **Fixed:** with another interface size than 100 %, a page shown at phone or tablet size had another width than chosen.
- **Fixed:** statistics of Umami and other services with a start and end time counted as a change, so every request asked and the limit of questions was soon reached. Queries of PostHog are now also known as reading when the saved address ends with /api.

## 1.8.0 - 2026-12-29

- **Moods:** change the whole feeling of Chilli in one click: colours, text and a background together. Nine to choose from, such as northern lights, city at night, rainy evening and soft morning. Undo takes it back.
- **Backgrounds:** nine pictures that Chilli draws itself, without a download, or a picture of your own. When an agent changes your picture, you can bring yours back.
- **Claude can change the mood:** say "make Chilli feel like a rainy evening", or let it make or find a picture and use it as the background.
- **Quick notes:** sticky notes above your sessions, with a button in the title bar and Ctrl+N (Cmd+N on a Mac). Make as many as you like, in groups, and pin the important ones; they save themselves. A deleted note can be brought back until you delete it forever, and earlier versions are kept. Tell Claude "add a note" and it appears there. The files have a folder of their own, which stays when Chilli is removed.
- **Chat with a local model:** ask a built-in model something without an agent, quicker and private. Switch the model at the top, stop an answer or ask for another one. Your chats are saved on this computer. The model sees only what you write or attach, and runs no commands. Open it from the + menu or Home.
- **Settings for each chat:** thinking on, short or off, longest answer, creativity, your own instructions, seed, stop words, answers in JSON and more. Save them as presets. The context size shows the memory it needs.
- **Chats beside your sessions:** open chats have their own cards and come back after a restart.
- **API keys for your projects:** save keys for Coolify, PostHog or any service in Settings > API keys, or import a `.env` file. Claude and other agents use them by name with `chilli-cli keys` and do not see them. Chilli asks you before a key is used, and every time a request can change something.
- **Claude sets up API keys, you only paste:** ask, for example, "set up the API key for Umami". Claude finds the address and everything else, a box opens, you paste the key, Chilli saves and tests it, and Claude goes on by itself. It works for several keys at once, for user name and password, and to replace an old key. Claude does not see the key.
- **A clearer page for API keys:** 28 services are ready, such as GitHub, GitLab, Stripe, Sentry, Vercel, Cloudflare, Supabase, OpenAI and Figma. Choose one and paste the key. Keys are grouped by project and show if the service takes them.
- **The chat answers anything, and knows Chilli:** a model helps with every subject. Ask about Chilli and it gets the matching pages of the built-in help, so it does not guess. Ask who it is and it says so, with the name of its model.
- **More for the chat:** attach text files, change a question and ask again, search in all chats, save a chat to a file and import it.
- **Stay awake, now also the screen and the lid:** two new switches in Settings > Keep awake. "Keep the screen on too" stops the screen from turning off and locking while an agent works. "Also with the lid closed" lets agents go on when you close the laptop; Chilli puts the setting back when they are finished.
- **Web search in the chat, also without a key:** a globe for each chat, off by default. The free search needs no account, about 100 searches a day: your question goes to You.com first, and if there is no answer also to Exa, then to Wikipedia. Or use your own key of Tavily or Brave Search, or your own SearXNG. The pages found stand below the answer.
- **Your own service in the chat:** any OpenAI-compatible address with your key, such as OpenRouter, or Ollama on your computer. It works without a local model. A line below the message says where your text goes, and keys are kept sealed.
- **Less memory:** Chilli keeps the graphics of fewer hidden sessions ready, frees them all when its window is out of sight for a minute, and stops the engine for local models when nothing used it for a while.
- **Long chats need much less memory:** with the Activity panel open, Chilli no longer grows with a chat of 100 MB and more. For old steps the panel keeps only the start of the output.
- **Find a model while you type:** results appear by themselves, without the Search button.
- **Built-in local models:** download a model from Hugging Face or add a `.gguf` file, and start Claude Code or OpenCode with it. The search shows the size of each model and if it runs well on your computer. Models you already have from LM Studio, Hugging Face, llama.cpp, Jan or GPT4All are found by themselves. No other program to install. Chilli says before the download whether it fits your computer.
- **Switch the local model in a running session:** click its name in the status bar. The session and its conversation stay. A switch waits until the current answer is finished.
- **The tab icon follows at once** when Claude or another agent starts or ends in a shell.
- **Pictures like in a gallery:** previous and next picture of the folder, zoom, drag, and a view that fills the window.
- **Picture previews stay off the input line:** pictures of an agent are shown only in the corner. In a shell the preview ends on the line that names it. After "Clear" they stay away.
- **Launchers in Settings** are one row each and open with a click. The Settings window is taller.
- **Panels keep their size:** the viewer with files, pictures and Activity keeps the width you drag, whatever you open. Each session has its own width for it and for the file explorer. Double-click the edge to reset it.
- **A cleaner `chilli-cli info`:** Chilli's name and version on top, quiet labels, thin bars and the colours of the pepper.
- **Shells on your phone:** type commands and find recent ones, if you turn on Settings > Phone > Type commands in shells.
- **The whole chat on your phone:** read back to the start and open long texts in full. Your own messages stay visible, also those sent while Claude is working.
- **Pictures in the phone chat:** larger, and they open on a tap.
- **Phone, smaller things:** plans and questions are shown, rows say how long a session waits, connection trouble is explained, nothing is sent twice. The computer can stay awake while phone access is on.
- **Home:** click the Chilli logo in the title bar: your open sessions with their state, start a session, recent folders, and links to Local models, Phone, Settings and Help.
- **All git projects in a folder:** open a folder that holds several projects, and Changes shows each with its branch and changes, also when the folder itself has no git. One question allows git in all of them, and the Git view has a project picker.
- **Agents can suggest a launcher or a watcher:** `chilli-cli ui suggest-launcher` and `chilli-cli ui suggest-watcher` show it in the window. A launcher is added only when you click Add launcher, and is never started. A watcher opens in the usual form, filled in; what it may decide, its sessions, hours and never-allowed list stay yours, and nothing starts until you confirm.
- **A nicer prompt from the start:** new shells show folder, git branch and the last result as coloured arrows. The new style Blocks adds Node version and time. A prompt you set up yourself stays as it is. Settings > Appearance > Prompt style has the others and "Off".
- **Another account in one step:** click + and choose "Claude with another account…", type a name and sign in once. From then on it is in the + menu. No folders or shell settings to edit. For Codex: Settings > Launchers > Use another account.
- **Ask an agent to change settings:** it can now also reach updates, stay awake, the memory warning, the background picture and where localhost links open. It knows the steps by hand for every setting and can open the page at the right place. What protects you, such as the agent switches, is still changed only by you.
- **The icon follows the program:** when Claude ends in a session, the session shows as a shell a few seconds later, and as Claude again when you start it.
- **Choose folders with a click:** launchers have a "Choose…" button for their folder and their account folder.

## 1.7.0 - 2026-12-28

The first public version, for Windows and macOS. The highlights: Chilli on the Mac does what it does on Windows, a browser beside every session with "Pick and ask", a Style page with ready-made looks and prompt styles, two accounts side by side, this computer's numbers in the memory panel, and updates that are ready when you are.

- **Text starts at the bottom:** a new terminal grows upwards, as in a chat. Programs that use the whole screen look as always. To start at the top: Settings > Terminal > Text starts at.
- **Tidier settings:** a search field finds a setting on any page. Rarely used pages and choices are folded away under "More".
- **Open with Chilli on a Mac:** right-click a folder in Finder and choose "Open with Chilli" (under Services). It opens a shell in that folder, also when Chilli is closed.
- **Windows, installed apps:** after a repair, Windows shows the plain version number. A quiet uninstall always refuses while sessions run.
- **Updates are ready when you are:** a new version is downloaded and checked in the background, and one click on **Restart to update** installs it. Your sessions keep running. Nothing is downloaded on a metered connection, and Settings > Updates has the switch.
- **Mac, default terminal:** Chilli can open script files, programs without a file ending and `ssh://` links (Settings > System). It asks before it runs or connects, never runs a downloaded file, and can give everything back.
- **Icons in styled prompts** (Oh My Posh, Starship, Powerlevel10k) show without installing a special font.
- **This computer in the memory panel:** processor, memory, swap, local disks and battery, and how much processor each session uses.
- **Low memory:** one notice when the computer is nearly out of memory, naming the session that uses the most. The switch is in Settings > Notifications.
- **`chilli-cli system`** gives agents and scripts the same numbers, with its own switch under Agent access. **`chilli-cli info`** prints a card about this computer.
- **Style page:** Settings > Appearance has a sample terminal that changes at once with every choice. Undo goes back step by step, and "Back to normal" restores the defaults.
- **Ready-made looks:** one click sets theme, accent, text and cursor together. "Surprise me" mixes a new readable one.
- **Prompt styles:** clean, arrows or two lines, with folder, git branch, Node version, the result of the last command and how long it took. For shells started in Chilli; off until you choose one, and your own shell files are not changed.
- **Background picture:** your own PNG, JPEG or WebP behind the text, with strength and blur. Chilli fades it until the text stays readable. Off until you choose one.
- **Day and night:** a light and a dark theme that follow the system. Off until you choose it.
- **Your own themes:** make one, with a warning when text is hard to read. Bring in themes from iTerm2, Windows Terminal and Ghostty, and save a look as a file to share it.
- **A look per project:** give a folder or a launcher its own theme or accent, for example red for a live server. Agents can see these looks, but cannot change or remove them.
- **Effects:** dim the panes you are not in, a soft colour fade, a retro screen. All are off at first.
- **Two accounts side by side:** a launcher can have its own account folder for Claude Code or Codex, for example one for work and one for yourself. You sign in there once, and the session comes back with the same account.
- **Claude conversations stay for a year:** Claude Code deletes conversations after 30 days. In Claude sessions that Chilli starts it keeps them for 365 days, unless your own Claude settings say otherwise. Settings > Launchers shows Claude's own number and can change it.
- **Codex conversations come back** after a restart of the computer, as those of Claude Code do.
- **Copy clean:** select text in a terminal, then Shift+right-click (or use the command list) to copy it without trailing spaces or the shared indent. "Copy as one paragraph" also joins lines that the agent had broken.
- **Ask about lines:** in the git view, choose lines of a change, write a question and send it to the session of that folder, with the file and the line numbers.
- **Codex usage limits:** while a Codex session is open, the status bar shows how much of the 5-hour and weekly limit is used, from the records Codex writes. What they do not say shows as "unknown".
- **Continue after the usage limit:** the switch and your text are kept when the window restarts. Then it waits for one click, on a notice that shows your text. The screen is checked again before anything is typed, and the switch goes off when the agent in the session ends or is replaced.
- **Typing for you:** Chilli checks again which agent runs in a session before it types there, and types nothing without a fresh answer.
- **Busy sessions do not get stuck:** a terminal could stop showing output for good after the window's page had to load again. Output while a tab comes back stays in order, and the first output of a new session is no longer missed.
- **A session that failed while the window was closed** keeps its tab and its last output, marked as ended.
- **After a crash of the page:** the window loads again by itself and says when unsaved changes in the editor were lost.
- **Tabs:** Chilli says when your open tabs cannot be saved. A new tab can no longer pick up the Claude conversation of a closed one.
- **`chilli-cli wait`:** waiting no longer holds up other commands. At most 8 can wait at once.
- **Problem report:** more of Chilli's own errors are in it, also those of the part that keeps your sessions running.
- **Mac, `chilli-cli`:** a command could rarely end without an answer.
- **Settings file:** a `config.json` with a comma too many, which many editors leave behind, works. It used to be refused.
- **Mac, `chilli-cli`:** it says at once that Chilli is not running. It used to wait and report a timeout.
- **Closing with the keyboard:** Cmd+W (Ctrl+Shift+W) closes Settings, Help or the command list when one is open, and never the session behind it.
- **Needs you:** a question is found while a program keeps drawing, and text that a command printed further up no longer counts as a question in a plain shell.
- **Screen readers:** questions and the command list say what they are and which entry is chosen. The Tab key stays inside a question.
- **Mac without Apple's developer tools:** the git view says that git is missing. macOS no longer asks to install the tools.
- **Mac, updates in the app:** Settings > Updates installs a version, newer or older, with one click, and your sessions keep running. Coming from 1.6.0 or earlier, end all sessions once first.
- **Mac, preview for agents:** stopping requests, working offline and a PDF in landscape work now. Answering requests, request details, a made-up place, another language and real clicks (in the agent's incognito tab, only on pages of this Mac) work in part; each command says what it does not cover. The bar counts blocked files.
- **Mac, the keyboard stays with you:** an agent working in the preview no longer takes it from your terminal.
- **Mac, copy and paste in text fields:** Cmd+V and Cmd+C in a search, rename or message box stay there. They used to go to the terminal. Cut, Undo and Redo work too.
- **Mac, notifications:** they have a sound, and Chilli tells you when macOS has them switched off.
- **Mac, window:** Esc no longer ends full screen, a window closed in full screen keeps its size, and menu actions bring a minimised window back.
- **Mac, errors:** after an unexpected error the window goes on and says so, as on Windows.
- **The preview on the Mac does what it does on Windows:** websites, tabs that come back, incognito tabs, sizes, pick and ask, importing sign-ins from a file, and agents with the same switches and the same `chilli-cli preview` commands. Staying signed in and websites for agents need macOS 14. What macOS does not allow is listed in docs/BROWSER.md.
- **Preview, one for each session:** the page of one session no longer shows in another. Closing a session ends its preview.
- **Every session has its own panels:** files, pictures, Activity and the file explorer stay with their session when you switch. A file that an agent opens waits in the session of that agent and no longer appears in the one you look at.
- **Preview, any website:** type or click any link and it opens in the preview, not only local pages. A website gets a private preview of its own, cannot reach this computer or your network, and agents cannot see it unless you allow it.
- **Preview, pick and ask:** press the pick button (Ctrl+Shift+K, Cmd+Shift+K), click a part of the page and write your question. The part stays marked while you write. The session beside it gets the question, what the element is and a picture.
- **Preview, like a browser:** the tabs are the top row, with the picture of each site and a sign while it loads. The address box suggests pages you opened before and searches with Google when you type words. A new tab lists running servers and recent pages. Ctrl+L, Ctrl+T, Ctrl+R and Ctrl+W work.
- **Preview, menus:** the page stays visible behind a menu or dialog. It used to disappear.
- **Viewer, order of tabs:** drag a tab to move it, or press Ctrl+Shift+Left or Right on it. It follows the mouse, and pages and files mix freely.
- **Preview, tabs:** the + button opens a new tab, and links that want a new window open in one.
- **Preview, easy to reach:** a button in the title bar. It hides the preview and brings back the tabs of the session as you left them. A session without tabs starts with an empty one.
- **Set up the browser:** the start page and the first empty preview ask whether agents may use the browser and, on Windows, whether pages are drawn with the graphics card. The … menu shows On or Off for every option.
- **Preview, smooth pages (Windows):** Settings > Preview has a switch that draws with the graphics card. Heavy pages scroll about twice as smoothly; it uses about 190 MB more memory. A Mac always draws with it.
- **Preview, no browser error pages:** Chilli says in plain words what is wrong, and opens the page by itself as soon as your server is up.
- **Preview, sizes and the whole window:** a button for phone, tablet and desktop size, and Ctrl+Shift+M (Cmd+Shift+M) for the whole window.
- **Preview for agents:** `chilli-cli preview` opens, reads and photographs a local page and shows its errors. One switch in the … menu gives agents the browser of the session: websites, tabs, clicking and typing. They can also hover, drag, choose from dropdowns, wait for text and change the size of the page. Any agent in a session can use it, not only Claude. All are off until you allow them, for one session or always, and Chilli asks in "Needs you".
- **Preview, stay signed in on websites:** Settings > Preview > Stay signed in now keeps your sign-ins on websites too, for all sessions. Saving passwords is a separate switch on Windows, and off.
- **Preview, incognito tabs:** … > New incognito tab starts without any sign-in and forgets everything when you close it.
- **Preview, tabs come back:** close Chilli and open it again, and every session has its preview tabs back.
- **Preview for agents, everything Playwright does:** fill whole forms, tick boxes, upload and drop files, answer dialogs, key combinations, the mouse at any place, highlight, check a page, PDF, video, a record of all steps, dark mode, whole window. In incognito tabs that an agent opens itself also scripts, cookies, storage, made-up answers, request contents, another place, language or phone, and recording what is done as commands. See `chilli-cli preview help`.
- **Preview, a key for each session:** a program can use only the preview of the session it was started in, also when it hides where it came from. Programs outside Chilli can no longer use a preview.
- **Problem report:** Settings > About shows facts about Chilli and its last errors, ready to copy. Chilli keeps its errors in a small file on your computer, without text of your sessions, and sends nothing.
- **Agents know Chilli by themselves:** Codex and OpenCode sessions get the same short note about Chilli that Claude Code sessions have. Nothing to set up. A note of your own in the settings of Codex stays.
- **`chilli-cli` keeps working after an update (Windows):** also in sessions that were started before it.
- **Preview, phone and tablet sizes stay in their place:** opening the console or making the pane smaller left the page too tall, and it covered the tabs and the address.
- **Preview, sign in with Google works:** sign-ins that pass through a very long address were stopped with "too long". The warning about a blocked page no longer shows keys from the address.
- **Preview, pictures and fonts from other sites load:** a local page shows covers, fonts and scripts from the internet, as in any browser. Your own network stays blocked. Settings > Preview, or the … menu, blocks other sites again.
- **Preview, a blocked download leaves the page alone (Windows):** it used to load the page again, so what you had typed was gone.
- **Preview asks before a sign-in is lost:** on the sign-in page of a website it offers to stay signed in, when that is off.
- **Preview, no ended servers:** opening the preview checks again whether the server of the session still answers before it is offered.
- **Preview, agents see the console again:** closing the console just before agents were allowed could hide the messages of later pages from them until the tab was closed.
- **Links open once:** Ctrl+click on a link while Claude Code runs in fullscreen opened it in the preview and in the browser. Right-click a web link to choose where it opens.
- **Lighter:** at most three previews stay loaded; the others keep their address and load again when you show them.

## 1.6.0 - 2026-12-24

- **Updates in the app:** "Update" appears in the status bar when a new version is out. Settings > Updates lists all versions with their notes and download counts. On Windows one click installs a version, newer or older, and your sessions keep running. On a Mac the button opens the download page. Chilli asks GitHub once a day; you can switch that off.
- **Git view:** see the history with a commit graph, the differences of each commit, the history of one file, and who changed each line. The Changes tab compares a file with the last commit, and the file list marks changed files. It only reads.
- **One name:** renaming a Claude Code session in Chilli renames it in Claude Code too, and the other way round.
- **Local models:** start OpenCode, Codex or Claude Code with a model that runs on your computer (Ollama, LM Studio or llama.cpp). Choose + > Local model…. Chilli installs nothing by itself and does not change your agent settings.
- **Phone, more ways to connect:** Tailscale (only your devices, or a public address that stays), your own Cloudflare tunnel, your own server, or the free address. Chilli shows the next step for each.
- **The free phone address is faster:** usually ready in under half a minute.
- **Lighter:** sessions you do not look at are no longer drawn, so several busy sessions need much less processor time. Reading long Claude Code conversations needs far less memory, and memory that is no longer needed goes back to the system.
- **Fixes:** A path with spaces in a folder or file name is one link in the terminal and opens the right file. Enter on Cancel no longer closes a session, and typing in the command list no longer goes to the session behind it.
- **Phone:** a Claude Code session opens as a chat. Write, speak, and add photos and files, also while Claude Code works. Pictures show in the chat. Every session has its own link.
- **Phone password:** every phone needs it on top of the code, and again after 5 minutes away.
- **Phone connection:** connect with one button. The code appears only when the address works, and switching phone access off and on keeps the address.
- **Message box:** attach files, and speak with the voice input of Windows or macOS.
- **Built-in manual for agents:** Claude Code sessions can look up every feature, shortcut and setting with `chilli-cli guide`, and explain them to you.
- **Launchers from `config.json`:** a tool can add a launcher for you.
- **Removed:** the card "While you were away". It read long conversations again and again and used a lot of memory.
- The menu for the look of the session list has icons and opens beside the list.

## 1.5.0 - 2026-12-23

- **Needs you:** one list with every session that waits for you. Answer Claude Code with one click or open the session.
- **More agents:** Claude Code, Codex, OpenCode and your own commands show working, needs you or finished.
- **Mac:** Chilli runs on Macs with Apple silicon, with its own window, menus and shortcuts.
- **Phone from any network,** without an account. Encrypted, off by default, and a new phone can only look.
- **Machines:** terminals and files on your own servers and laptops over SSH.
- **Task queue,** and continuing a session after a usage limit ends.
- **While you were away:** what each session did, which files changed and whether tests really ran.
- **Keep awake:** the computer does not go to sleep while an agent works.
- **Start page and Setup program** for Windows.
- **Activity and Files** follow the session you are in and show live output, changed lines and pictures.
- **Agent access:** one place in the status bar with a switch for each part.
- Links to localhost open in the preview, others in your browser. The preview can stay signed in.
- Chilli asks before it runs git in a folder for the first time.

## 1.4.2 - 2026-12-23

- **Watcher:** one Claude Code session can steer others within rules you set, and stops at your limits.
- Separate switches for typing into sessions, reading them and answering permission questions.

## 1.4.1 - 2026-12-23

- Smoother scrolling while several sessions print output.

## 1.4.0 - 2026-12-22

- **`chilli-cli ui`:** agents and scripts can see and arrange the window, and take a screenshot of it. Each has its own switch.
- `chilli-cli send` is refused while a session shows a permission question.
- Every session knows its own number in `CHILLI_SESSION_ID`.

## 1.3.4 - 2026-12-22

- New sessions can open as a split.
- Fixed: renaming sessions and groups, dragging groups, and clicks that got lost while the list updated.
- Sharp window and taskbar icons at every screen scale.

## 1.3.2 - 2026-12-22

- Launchers accept `--add-dir` and, after a warning, `--dangerously-skip-permissions`. Sessions that skip permissions show a red badge.

## 1.3.1 - 2026-12-21

- The Chilli logo and the theme "Chilli Brand".
- Clicking a folder path opens the file explorer there. Links to files work in more forms.

## 1.3.0 - 2026-12-21

- The app got its name, Chilli Terminal.
- **Help in the app** with a tour and a list of shortcuts.
- **Localhost preview** beside the terminal, with console and network panel.
- **`chilli-cli`** for scripts and agents.
- **Workspaces and layouts:** save a set of sessions and open it again.
- **Phone access,** first version.

## 1.2.0 - 2026-12-20

- **Activity:** the commands of a Claude Code session, live.
- The session list can be at the left, right, top or bottom.
- Scripts open as text and are never run.

## 1.1.0 - 2026-12-20

- Split panes, a built-in editor, and a viewer for PDF, tables, audio, video and zip files.
- Jump to the session that needs you.
- A question before several lines are pasted into a program that would run them.

## 1.0.0

- First version: sessions that go on after the window is closed, file explorer, viewer and themes.
