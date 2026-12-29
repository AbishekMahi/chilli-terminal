# Phone access

Read your Chilli sessions as a chat on your phone, on any network, and answer or write to them if you allow it. No router
changes, and with the free address no account and nothing to install on the phone. It is **off by default** and switches itself off after a time you set.

> Read this first: while it is on, this PC can be reached from the internet by the phones you paired. A phone that may
> answer can say yes to what an agent asks, which can change files and run commands. Leave phones on "look, not answer"
> unless you need more. Details and risks: [REMOTE-SECURITY.txt](REMOTE-SECURITY.txt).

## Start it

1. Settings > **Phone** (or the palette: "Phone access…").
2. **Choose a phone password** (once, at least 6 characters). Every phone needs it on top of the code.
3. Choose **how to connect** (see below). If something is missing, the page shows the one next step. Chilli installs nothing and
   signs in nowhere by itself.
4. Press **Connect a phone**. The two Cloudflare ways need a helper: the first time, Chilli asks before it downloads it
   (cloudflared by Cloudflare, 56 MB, from github.com) and checks that it is exactly the expected file.
5. When the address works, a code appears. Scan it with the phone's camera, tap **Connect** and type the password. The code works once, for 2 minutes; **Show code** makes a new one.

**Keep awake while phone access is on** (off by default) keeps the computer from sleeping, only on mains power.

**Time and port** at the bottom holds when it switches off and the port on this computer.

## The password

- Asked when a phone connects, after 5 minutes away, after **Lock now** on the phone and after **Lock all phones** in Chilli.
- Three wrong tries end a pairing, five wrong tries remove a paired phone. A link to a session alone opens nothing.
- Forgotten: **Change…** in Settings > Phone sets a new one; every phone then has to type it.

While it is on, the status bar shows **Phone access on** with **Stop** next to it. Stop cuts everything at once. So does closing
Chilli.

## On the phone

- The list shows each session as needs you (and for how long), working or finished. A Claude session opens as a **chat**;
  **Terminal** shows its screen. A session with a local model names it. In a session, a bar above the input leads to the next one
  that needs you.
- A plan or a question with choices is shown in the chat to read; choose on the computer.
- **…** in a session: share or copy its link, its session ID, the command to continue it, the text, and all web links in it.
- Every session has its own address. **Open on phone…** in the menu of a session in Chilli shows a code that opens exactly this one.
- The whole conversation can be read: scroll to the top or press **Show earlier messages**; **Show all** brings a long text in full. A message you send while Claude is working shows as waiting until Claude has it.
- Pictures: a phone that may answer sees the pictures Claude looked at or named, and those you sent. Tap one to open it.
- You can send at any time. While Claude works, Claude itself queues the message. Only an open permission question comes first: answer it and the message follows. The square button stops Claude.
- The bell plays a sound (and vibrates on Android) when a session needs you. This works only while the page is open and
  the phone is awake. **Nothing arrives when the page is closed or the phone is locked.**
- With **Allow answers…** switched on for this phone in Chilli, you get Yes and No as buttons, and a field for a short
  message (up to 500 characters) at any time. **+** adds up to 5 photos or files, the microphone turns speech
  into text (done by the phone's browser, so by Apple or Google; nothing is sent until you tap the arrow). Chilli looks again right before it sends: if the question changed, nothing is sent.
  An answer that takes more than 15 seconds to arrive is refused as too late. Claude's other choices, like "don't ask again", are
  only on the PC.
  Some questions can only be answered on the PC, for example when not all of it fits on the screen or a password is in it.
- Answers end when phone access stops. Allow them again next time.

## Plain shells

A session without an agent shows its terminal. To type there, open Settings > Phone on the computer while phone access is on
and turn on **Type commands in shells**. Read this first: anyone with a paired phone and its password can then run any command
on this computer. It is off again when phone access stops.

- A command box above the keyboard, and a row of keys: Esc, Tab, Ctrl+C, arrows, Enter, Ctrl+R, Ctrl+L, Ctrl+D.
- The clock button lists recent commands: those sent from this phone and those of the shell's own history file. Search, tap one
  to put it into the box; it runs only when you send it. A shell may write its history file only when it ends (zsh on a Mac
  does by default), so the newest commands typed on the computer can be missing.
- While a program runs, the phone names it, and what you send goes to that program.
- **…** has wrapping, text size and copying the output. The arrow button jumps to the newest line.
- Sessions with a coding agent keep their own rules: there you answer and write as described above.

## Which way to connect?

| Way | Account | Address | Phone needs | Who can open the page | Wait |
|---|---|---|---|---|---|
| Tailscale, only my devices | Tailscale, free for personal use | stays | the Tailscale app | only devices of your Tailscale network | seconds |
| Tailscale, public address | Tailscale, free for personal use | stays | nothing | anyone who knows it | up to 10 minutes the first time, then seconds |
| Free Cloudflare address | none | new after Chilli closes | nothing | anyone who knows it | usually under half a minute, at times some minutes |
| My own address: Cloudflare tunnel | Cloudflare, with a domain there | stays | nothing | anyone who knows it | seconds |
| My own address: own server | a server and a name | stays | nothing | anyone who knows it | seconds |

All of them work away from home. Opening the page is not enough to get in: the code, the phone's key and the password are needed
with every way. If Tailscale is on this computer, Chilli recommends the first way, otherwise the free address.

A web server on this computer alone does not help: a computer at home cannot be reached from the internet, whatever runs on it.

## Tailscale

1. Install Tailscale (tailscale.com/download) and sign in. For *only my devices*, install its app on the phone too, with the
   same account.
2. Settings > Phone: choose one of the two Tailscale ways. Chilli asks Tailscale whether it is ready and says what is missing.
3. **Connect a phone**. The first time, Tailscale may want you to allow https addresses (and Funnel, for the public address) for your
   network. Chilli shows a button that opens that page and goes on by itself when you have allowed it.

The computer's name in Tailscale becomes part of the address, and names with an https certificate are listed publicly. Choose a
neutral name.

Chilli uses port 443 of the Tailscale address. If you already serve something there, Chilli changes nothing and says so. The entry
exists only while phone access is on: Tailscale removes it when Chilli stops, also after a crash.

The public address uses Tailscale Funnel, which is a beta with limited speed. Tailscale's pages disagree about which Mac version
can do it; if yours cannot, use one of the other ways.

## Free Cloudflare address

It comes from Cloudflare's "quick tunnel". Cloudflare offers it without an account for testing and development and promises
nothing about it: it can be slow, end, or be blocked on some networks. **The address stays until you close Chilli** or take a new
one, also when you switch phone access off and on. After that, scan a new code: old bookmarks do not work and phones of the old
address are forgotten.

A new address first has to become known at Cloudflare. Chilli makes the connection with HTTP/2, because Cloudflare then
passes requests on sooner. Measured in December 2026 on one home line, from the start of the helper until the address worked, two
runs each: 11 and 16 seconds with HTTP/2, 56 and 59 seconds with the helper's own choice (QUIC). If HTTP/2 is blocked, Chilli
tries the helper's own choice.

What you see and send is encrypted between your computer and your phone; Cloudflare cannot read it. But Cloudflare delivers the
page that does this, so you trust Cloudflare not to change that page. If you do not want that, use Tailscale for your own
devices only, or your own server.

## Your own Cloudflare tunnel

For a domain that is already at Cloudflare. Once, in the Cloudflare dashboard:

Use a tunnel that serves only Chilli. While phone access is on, every public name of the tunnel leads to this computer, and Chilli protects only its own.

1. Create a tunnel (type cloudflared) and copy its token, the long text that starts with `eyJ`. Do not run the command it shows.
2. Give the tunnel a public name, like `phone.example.com`, with the service `http://localhost:47821` (the port under *Time and port*).

In Settings > Phone choose *My own address*, then *My Cloudflare tunnel*, type the name, save the token and press **Connect a phone**.
The token is sealed for your account on this computer and is not shown again. **Forget** deletes it here; to make it useless
everywhere, renew it at Cloudflare. If you use Cloudflare Access for this name, sign-in pages in front of Chilli can keep the check
from succeeding.

## Your own server

Nobody else is in between, the address stays, and phones stay paired. You need a server you can reach with ssh by key and a
name that points to it.

On the server, once:

- a user only for this, with this one line in its `authorized_keys` (47821 is the port in Settings > Phone):

  ```
  restrict,port-forwarding,permitlisten="127.0.0.1:47821",command="/bin/false" ssh-ed25519 AAAA... chilli
  ```

- a web server with https that passes the name on to `127.0.0.1:47821` and keeps the name and WebSockets. With Caddy that is all of it:

  ```
  phone.example.com {
      reverse_proxy 127.0.0.1:47821
  }
  ```

  With nginx (the certificate comes from certbot, for example; not tried with Chilli yet):

  ```
  server {
      listen 443 ssl;
      server_name phone.example.com;
      ssl_certificate     /etc/letsencrypt/live/phone.example.com/fullchain.pem;
      ssl_certificate_key /etc/letsencrypt/live/phone.example.com/privkey.pem;
      location / {
          proxy_pass http://127.0.0.1:47821;
          proxy_http_version 1.1;
          proxy_set_header Host $host;
          proxy_set_header Upgrade $http_upgrade;
          proxy_set_header Connection "upgrade";
          proxy_read_timeout 1h;
      }
  }
  ```

On this PC: connect once with `ssh phone-user@example.com` in a session, so that you check and accept the server's identity. Then in
Settings > Phone choose *My own address*, then *My own server*, type the address and the ssh login, press **Connect a phone**. If the connection drops, Chilli tries
again. Leave the ssh login empty if you make the connection with another program.

## Stop, remove

- **Stop**: ends the connection, all phones and all answer rights at once.
- **Disconnect all**: drops the phones; they connect again.
- **Remove**: forgets a phone; its key no longer works. **Forget this PC** on the phone does the same.
- With an address that stays, a phone you have not used for 30 days is forgotten.

Starts, stops, pairings and answers are logged (never what was in them, no names, no addresses) in `remote-audit.log` in Chilli's local
data folder.
