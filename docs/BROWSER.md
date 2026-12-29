# Browser preview

The preview is a pane next to your terminal that shows a web page: a website, or your own dev server on `localhost`, `127.0.0.1` or `[::1]`, or a local `.html` file. It comes with a small console / network panel. You can also let an agent look at it and use it. **Every session has its own preview**: a page you open in one session never shows in another.

It is not a full browser: it has no extensions and no downloads.

## Open it

- Click the globe in the title bar, press **Ctrl+Shift+U**, or run **Preview: open a page…** from the palette (Ctrl+Shift+P).
- Type an address in the URL bar and press Enter. All of these work:
  - `5173` or `:5173` (becomes `http://localhost:5173/`)
  - `localhost:3000/app`
  - `http://127.0.0.1:8080/`
  - `https://localhost:8443/`
  - `C:\site\index.html`
  - `example.org` or any other website (becomes `https://`)
  - words that are no address, such as `how to bake bread`: they are sent to Google as a search when you press Enter, never while you type
- While you type, pages you opened before are suggested. The list is only on this computer, without the end of addresses after `?`. Remove a page with × on the page of a new tab, or all with **Clear**.
- When a terminal prints a local URL (for example Vite's `Local: http://localhost:5173/`), a small **Preview localhost:5173** chip appears in the status bar. Click it to open the preview. The chip appears only when something answers at that address, and goes when the server ends. It never opens anything by itself; × hides it until a new URL is printed.
- The globe hides the preview and brings it back with the same tabs. Every session has its own tabs. A session without any gets an empty tab: nothing opens by itself. Closing all tabs starts from scratch. After a restart of Chilli the tabs come back.

## Tabs

Click **+** in the tab row for a new tab. A link that wants a new window opens in a new tab when you click it. Drag a tab to move it; pages and files mix freely. Close a tab with × or a middle click. A session can have 8 tabs; at most three pages stay loaded over all sessions, the others load again when you show them.

The tabs of one session share their sign-ins, but a website never shares with a page of this PC, and a tab with imported sign-ins stays on its own. Agents use the tab in front.

The preview sits in the viewer pane on the right. You can resize that pane by dragging its left edge. In a narrow window (about 400 px) the pane covers the window like the file viewer does. When you switch to another session you see the preview of that session, or none. Open files, Activity and the file explorer belong to their session in the same way. Closing a session ends its preview.

When you close Chilli and open it again, each session gets its tabs back; they load when you look at them. Addresses are kept without values that can be keys. Incognito tabs and tabs with imported sign-ins are not kept.

## Incognito tabs

… > **New incognito tab** starts without any sign-in, uses a profile of its own in memory, and forgets everything when you close it. Two incognito tabs share nothing; a window that a page opens belongs to the tab of that page. An agent can open one for its tests, and only there can it run scripts and read cookies ([BROWSER-AGENT-API.txt](BROWSER-AGENT-API.txt)). The bar below the page says so.

## Pick a part of the page and ask about it

1. Press the pick button in the bar, or **Ctrl+Shift+K** (Cmd+Shift+K on a Mac).
2. Point at the page and click. **Arrow up** takes the part around it, **arrow down** goes back, **Enter** picks, **Esc** stops. The page does not get your click.
3. Write your question and press **Enter** (**Shift+Enter** makes a new line).

The session beside the preview gets your question, the address and size of the page, the element with its CSS selector, text, styles and the start of its HTML, and the path of a picture. If the session holds text you have not sent, or asks you something, Chilli says so and types nothing. **Copy** puts the same text on the clipboard.

What you typed into fields is not in the text, and neither is the end of addresses after `?`. The picture shows the page as you see it, so look at it before you send. An `@` in text of the page becomes `(at)`, so that a page cannot make the agent open a file. The picture is made when you pick and written to a private folder (`preview-picks`) only when you send; pictures older than a day are deleted. On a signed-in page of this computer the picture is off until you tick it. The picker runs in a world of its own inside the page. While you write, the part stays marked in the page; the mark goes when you send or close the question.

## When a page does not open

Chilli shows its own short message instead of the error page of the browser engine: the server is not running, it is slow, it closed the connection, the certificate is not trusted, the file is gone, or the page crashed. While the server is not up, the preview keeps looking for it and opens the page by itself as soon as it answers. An answer with an error (404, 500) shows as a line above the page.

## The whole window

Press **Ctrl+Shift+M** or the button in the bar. The page fills the window; your sessions keep running. **Esc** or the same button goes back.

## Links to this PC

Click a `localhost`, `127.x` or `[::1]` link in a session, a Markdown or text file, or the activity view: it opens in the preview. **Ctrl+click** opens it in your normal browser, and **right-click** shows both. **Settings > Preview > Open localhost links in** swaps the two. Every other web link opens in your normal browser; right-click it in a session for **Open in the preview**.

## The bar

| Control | What it does |
|---|---|
| ‹ › ⟳ | Back, forward, reload (stop while loading) |
| Address | An address or words to search for. The picture in front of it says if the connection is safe; click it for more. A refused address shows the reason. |
| Page size | As wide as the pane, or phone, tablet or desktop: 400×860, 820×1180 or 1440×900, or a **Custom size…** |
| Pick | Click a part of the page and ask about it |
| Rotate | Swaps width and height (device sizes only) |
| `>_` | Console and network panel; the red number counts errors. It shows when a local page has errors; else use … > **Console and network** |
| … | Open in your browser, Screenshot, Copy console log, Auto-reload, Allow external resources, Let agents use the browser, Stay signed in, Import sign-ins from a file…, Delete saved sign-ins…, Close |

With a device size, the page really lays out at that width. If the pane is narrower than the device, the page is scaled down to fit and the scale is shown under the frame (for example `1440 × 900 · 31%`). Nothing is injected into your page to do this.

**Shortcuts while the preview has focus.** Chilli's own Ctrl+Shift / Alt shortcuts and Ctrl+Tab still work. **Ctrl+L** (address), **Ctrl+T** (new tab) and **Ctrl+W** (close the tab) work like in every browser; on a Mac with Cmd. Other plain Ctrl+letter shortcuts (copy, paste, undo, select all) and F5 / F12 go to your page.

## Console, network, page info

Open the panel with the `>_` button or **Preview: show console and network**. It has three tabs:

- **Console**: `console.*` messages, uncaught errors and browser messages (for example "Failed to load resource"). It keeps the last 1000 entries and has a level filter (All / Errors / Warnings), a text filter, Clear and Copy.
- **Network**: only the requests worth looking at: failed ones, status 400 or higher, requests the preview blocked, and slow ones (1 s or more). It keeps the last 500. No headers or bodies are kept. Secret-looking query values (`token=`, `code=`, `key=`, `session=`, …) show as `redacted`.
- **Page**: title, address, viewport, load time, engine and blocked requests.

The capture only runs while the panel is open (or while Agent access is on), so it costs nothing otherwise. **Preview: copy console log** copies the log as text.

## Screenshots

**Preview: screenshot** (palette or … menu) copies a PNG of the page to the clipboard. The file is also kept for 10 minutes in a private folder (`%LOCALAPPDATA%\Chilli\preview-shots`, readable only by you). All files there are deleted when the window closes.

## Auto-reload (off by default)

… > **Auto-reload on file changes** reloads the page about 0.4 s after a file changes. It watches the session folder, or the folder of a local `.html` file. `node_modules` and `.git` are ignored. Most dev servers already reload by themselves (hot module reload); this is mainly for plain HTML files.

## What is blocked (privacy and safety)

- **Its own browsing profile.** The preview uses a separate, private (InPrivate) profile for each session. It cannot see the cookies, logins, cache or storage of Chilli's own page or of your real browsers (Edge, Chrome …), and they cannot see its data. Nothing is kept after you close the preview, unless you turn on **Stay signed in** (see below).
- **Websites** open only when you type the address or click a link to it (on a Mac a bar asks first when a local page leads there). A website never shares sign-ins or data with a page of this PC. It cannot open or load anything of this computer or its network, and agents cannot see it unless you allowed them the whole browser. Without that they get only what you pick and send. A page that sends you to a website by itself is stopped, and a bar offers **Open here**. A website never gets such a button for an address of this PC: type it yourself.
- **Local addresses.** Allowed:
  - `http(s)://localhost`, `*.localhost`, `127.x.x.x` and `[::1]` on any port
  - local `.html`, `.htm` and `.svg` files on a local drive
  - hosts you add to `preview.allowHosts`
- **Refused:** LAN addresses (`192.168.x.x`, `10.x`, …), `0.0.0.0`, network shares, and odd address forms that hide another host (`http://localhost@evil.com`, `http://2130706433`, …).
- **Redirects and new windows** that you did not click are blocked when they lead somewhere else. A bar shows the real address and offers **Open here** and **Open in your browser**.
- **Requests to other sites** (scripts, fonts, pictures, analytics) load as in any browser. Your own network stays blocked: LAN addresses and names such as `nas.local`. … > **Files from other sites**, or the same switch in Settings > Preview, blocks them for all sessions and is remembered; the **N requests blocked** badge then counts them. Page navigation stays local.
- **Always off:**
  - downloads
  - camera, microphone, location, notifications and clipboard reading
  - HTTP sign-in prompts, and password saving unless you turn it on (Windows)
  - extensions
  - links that start other programs
  - DevTools (unless `preview.devtools` is `true`)
- **The page cannot talk to Chilli.** It has no message bridge and no host objects.
- **HTTPS certificate errors** are never accepted silently. For your own self-signed local certificate, the bar offers **Trust for this session**. You confirm first, and the trust is forgotten when Chilli closes.
- When the pane is hidden (another viewer tab, viewer closed, window minimised), the page is **paused** and resumes when shown. It keeps running when you only switch to another app, so live reload keeps updating.
- Closing the preview (× on its viewer tab, **Preview: close**, or Ctrl+Shift+U again) **ends its process** and frees its memory.

Open risks (the full list is in [BROWSER-DESIGN.txt](BROWSER-DESIGN.txt)):
- WebSocket connections from your page to other hosts cannot be blocked.
- A website can try a WebSocket to a server on this PC, as in every browser. Most dev servers refuse that.
- For websites, and while **Files from other sites** is on, outside host names are not checked for pointing at your LAN.

## Staying signed in (off by default)

… > **Stay signed in**, or **Settings > Preview**. While it is off, the sign-in page of a website offers to turn it on. The preview then keeps its own cookies and site data when you close it, in `%LOCALAPPDATA%\Chilli\preview-signins`. Only your Windows account can open that folder. It is still separate from Chilli's own page and from your browsers.

- It counts for websites and for pages of this PC, for all sessions. The two are kept in separate profiles and never meet. Incognito tabs use neither.
- Agents that you allowed to use the browser use the websites as you. They never get cookies or passwords.
- Google may refuse a sign-in in a built-in browser. Chilli does not pretend to be another browser to get around that.
- **Offer to save passwords** is a switch of its own, off by default: a page can show a password that was filled in, and an agent could use it. Saved passwords go with **Delete saved sign-ins…**.
- Sign-ins that a site ends with the browser are kept for 30 days.
- It runs its own browser engine, so it uses more memory while it is open.
- **Delete saved sign-ins…** closes the preview, waits until its engine has ended and removes the whole folder. If a file is still in use Chilli says so and deletes it at the next start. Turning **Stay signed in** off deletes it too.
- Only your own yes turns it on. A folder that appears there by itself is not used.
- While the preview is signed in, a link or an address chip to a port on this PC that you have not opened since Chilli started asks first, and names the port. An address you type yourself opens at once.
- A screenshot of a signed-in page is only put on the clipboard; its file is deleted right away.
- Any program that runs as you can read that folder, as with every browser. Do not keep sign-ins you would not keep in a browser.

## Importing sign-ins from a file

Chilli never reads the cookie stores of Chrome, Edge, Brave, Firefox or any other browser. If you want to use a sign-in you already have:

1. Export the cookies of that one site with a cookie extension in your browser (`cookies.txt` or JSON).
2. … > **Import sign-ins from a file…**, choose the file, then tick the sites.
3. **Delete the file.** Anyone who has it can sign in as you. Chilli keeps no copy and reminds you.

Only sites the preview can open are offered: this PC, and names in `preview.allowHosts` (which must point to this PC or your local network). Sign-ins for internet sites are left out, because the preview does not open those sites. A cookie for `localhost` is shared by every port on this PC. Limits: 2 MB and 5000 cookies; damaged or out-of-date entries are left out and counted. Without **Stay signed in**, the import is forgotten when you close the preview.

After the import the open page loads again, if you opened it yourself. A page that an agent opened is closed before the sign-ins go in.

## Letting agents use it

An agent can read the preview through a local pipe ([BROWSER-AGENT-API.txt](BROWSER-AGENT-API.txt)), on Windows and on a Mac. It can:
- open a **local** address, reload, and see the address and title
- read the page text (from the accessibility tree)
- read the console and failed requests
- take screenshots at a chosen width
- with a second switch: click, type, press a few keys, scroll, go back and forward
- with the switch for the whole browser: open websites and use the tabs

While you look at the page, the cursor of the agent glides to each place, clicks, types, drags and scrolls, and the foot of the pane says the step. This is a drawing of Chilli in a script world of its own (`web/preview-cursor.js`): it takes no click, and it is hidden in the pictures for the agent. **Pause** gives you the page, and no agent sees it until you click **Continue**. An agent can also hand it to you, for example for a sign-in.

It **cannot** run a script of its own in your page or read your cookies, and it reaches websites only with that last switch. In an incognito tab that it opened itself it can do both.

Agents use the command `chilli-cli preview` ([BROWSER-AGENT-API.txt](BROWSER-AGENT-API.txt)); Claude Code sessions started in Chilli know about it. An agent gets the preview of its own session, not those of others. When the switch it needs is off, Chilli puts the question into **Needs you**, at most every ten minutes for each session.

- **Off by default, one switch.** Turn it on with … > **Let agents use the browser**; Chilli asks first. **Allow** counts for this session, **Always allow** for every session and after a restart, until you turn it off in Settings > Preview.
- Agents can then open any website there, read it, take pictures, click, type, send forms, go back and forward and use the tabs. Where you signed in yourself in this preview they act as you. Text on a website can try to trick an agent. Pages of your network stay closed to them, and no call returns cookies. What a button does, it really does.
- A signed-in preview of this PC needs its own yes each time it is opened, also with Always allow.
- `"preview": { "allowAgent": true }` in config.json lets agents only look at local pages in every session from the next start of the window.
- While it is on, the pane shows **Agents can see this preview** or **Agents can use this preview**. It flashes on every call; click it to turn access off.
- **While the preview is signed in** (kept or imported sign-ins) agents are blocked, even with the switch on. Click **Agents blocked: signed in** to allow them until you close the preview. They then see what the signed-in pages show. No call returns cookies or storage, but a page that an agent wrote itself on this PC could show it the sign-in.
- Every call is logged without content in `%LOCALAPPDATA%\Chilli\logs\preview-agent.log`.
- Any program running as you can use the preview of a session you allowed.

## What differs on a Mac

The preview uses WebKit, the engine of macOS, instead of WebView2. Everything above works the same, with ⌘ instead of Ctrl, except:

| | On a Mac |
|---|---|
| Stay signed in | needs macOS 14. The sign-ins are kept by WebKit in stores of Chilli, not in a folder of files |
| Websites for agents | need macOS 14, because their traffic goes through a filter |
| Offer to save passwords | not possible: macOS keeps that for Safari |
| "N+ requests blocked" | only blocked pictures, scripts and styles are counted, because WebKit does not tell about the others |
| Requests in an incognito tab of an agent | `route --stop` and `online off` hold for everything. Other routes, changed headers and `request` hold only for fetch and XMLHttpRequest |
| Language of an agent's tab | holds for the scripts of the page; the server and form fields keep the language of the Mac |
| Smooth pages | no switch: a Mac always draws with the graphics card |
| Not possible | a slow network, permission for notifications, another time zone, less motion, more contrast, forced colours, WebP pictures. Each says so |
| Clicks and keys of an agent | a left click is a real one only in the agent's own incognito tab, on a page of this Mac, and on a button, link, text field, checkbox or radio button. All other clicks and all keys are made inside the page, so a page that takes only real input does not react |

## Settings (`%APPDATA%\Chilli\config.json`)

On a Mac the file is `~/Library/Application Support/Chilli/config.json`. All are optional. Defaults are shown below.

```json
"preview": {
  "allowHosts": [],          // extra hosts: "dev.test", "*.dev.test", "192.168.1.20" (names must resolve to loopback/LAN, checked per request)
  "allowAgent": false,       // Agent access at start-up (the pane toggle changes it for the session)
  "engine": "shared",        // "shared" (one extra renderer process) or "separate" (own browser process, more RAM)
  "openLinks": "preview",    // localhost links: "preview" or "browser" (Ctrl+click opens the other one)
  "devtools": false          // allow F12 / Inspect in the preview
}
```

The shortcut can be changed with `"keys": { "preview": "ctrl+shift+u" }`.

## Memory

- Opening the preview on a small page adds about one renderer process (shared engine). How much it uses depends on your page.
- Closing it ends that process.
- At most three previews stay loaded. The one you used longest ago goes to sleep, and so does one that was hidden for half an hour. It keeps its address and loads again when you show it. What you typed into its page is lost then.
- Nothing is loaded before the first use: the extra script and styles load on first open.
