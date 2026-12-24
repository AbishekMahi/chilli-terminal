# Workspaces and layouts

A **workspace** is a saved set of the sessions you have open: their folders, names, groups, split layout, the focused session,
text size and the position of the session list. For Claude sessions it also keeps the conversation id, so they can continue where they left off.

Open it from the command palette (**Workspaces…** or **Save workspace…**) or **Settings > Workspaces**.

## Save

1. Type a name.
2. Choose how it is protected:
   - **Windows account** (default): only your Windows user on this PC can open it. Nothing to remember.
   - **Passphrase**: tick "Protect with a passphrase" and type one of at least 10 characters. You need it to open the
     workspace, on this PC or another one. There is no way to recover a forgotten passphrase.
3. **Save workspace**. Saving with a passphrase takes about a second (the key is stretched 600,000 times on purpose).

## Open

**Open** a workspace from the list (a passphrase workspace asks for its passphrase first). Its sessions open next to the
ones you have; nothing is closed.

If the workspace has Claude sessions, Chilli asks first:

- **Resume conversations**: each Claude session starts `claude --resume <its conversation id>`.
- **Start fresh Claude sessions**: new conversations in the same folders.
- **Cancel**: nothing opens.

Only resume workspaces you saved yourself.

What a workspace can never do:

- run a command: no command line is stored, only "shell" or "Claude" plus the folder;
- open a network folder: folders that are not on a local drive (`\\server\share`, device paths) open in your home folder;
- pass anything but a checked conversation id to Claude.

**Rename** (a passphrase workspace needs its passphrase) and **Delete** (click twice) are next to Open.

## Layouts

A layout opens new sessions in the folder of the session you are in:

- **Dev: 3 sessions**: three shells.
- **Claude + shell split**: Claude on the left, a shell on the right.
- **2x2 grid**: four shells in a grid.

**Save current layout…** keeps only the kinds of sessions (shell or Claude) and the split layout: no folders, names
or conversation ids. Layouts are also in the palette as **Layout: ...**.

## Where the files are

`%APPDATA%\Chilli\workspaces\<id>.emws`, with `<id>.emws.bak` holding the previous version (used automatically if a file
is damaged). Each file is encrypted with AES-256-GCM; the header (name, number of sessions, protection, dates) is readable
without the passphrase but cannot be changed without breaking the file. A changed or damaged file is refused, never
half-opened. Workspace names and the number of sessions are therefore not secret: do not put secrets in a name.
