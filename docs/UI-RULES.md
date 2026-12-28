# Chilli UI rules

For everyone who adds or changes a screen. No new libraries, fonts or colours. Do the one-minute checklist at the end for every new screen.

## 1. Say less

| Do | Don't |
|---|---|
| One clear home per feature. Other places link to it. | Show the same list or number in a second panel. |
| Show the few things a newcomer needs. Put the rest under "More". | Put a config key, file path or log name in the first sentence. |
| Hide a control that cannot work here. | Leave a dead or greyed-out button without a reason. |

## 2. Names: one word per thing

Use these words in buttons, menus, tooltips, messages and help.

| Word | Means | Don't say |
|---|---|---|
| **session** | one running shell or agent | tab, chat, terminal (for the thing you open or close) |
| **group** | named set of sessions in the list | folder, project |
| **pane**, **split** | a part of a split view; to divide the view | window, tile |
| **launcher** | your own one-click start | project, profile |
| **workspace** | a saved set of sessions | snapshot, tab set |
| **layout** | empty sessions in a split pattern | template |
| **file explorer** | Chilli's file panel | folders panel, tree |
| **Windows Explorer** | the Windows program | Explorer on its own |
| **viewer** | the pane on the right that shows files | preview (that is the localhost preview) |
| **needs you** | an agent waits for an answer | asking, blocked, attention |
| **working / finished** | the other two states | busy, idle, done, quiet |
| **machine** | another computer you reach | host, remote, node |
| **agent** | Claude Code, Codex, OpenCode ... | bot, worker. Write "Claude" only for things that work with Claude alone. |
| **shortcut** | a key combination | hotkey, binding |

Sentence case everywhere ("New shell", not "New Shell"). "…" at the end only when the button asks for more before it acts. The product is **Chilli Terminal**, in short **Chilli**.

**Other companies' names.** Never put another product's or company's name in the name of a feature, theme, switch, icon or of Chilli itself, and never draw or imitate its logo. Plain text that says what runs is fine.

| Do | Don't |
|---|---|
| "Activity", "Let an agent control the window", theme "Coal" | "Claude activity", "Let Claude control the window", theme "Claude Black" |
| "Works with Claude Code", "New Claude session", "Codex is not installed" | "Made for Claude Code", "official", "partner" |
| Chilli's own `agent` icon (speech bubble with a prompt) for every agent | A burst, knot or other shape that looks like a company's mark |

## 3. Space and size

| Do | Don't |
|---|---|
| Use steps of 4: gaps 4, 8, 12, 16; panel padding 12 to 16; dialog padding 16 to 22. | Invent 7, 9 or 13 px gaps in new code. |
| Corners: 4 to 6 buttons and rows, 8 to 10 popups and dialogs. | Mix sharp and very round corners in one panel. |
| Text: 11 small notes, 12 to 12.5 controls, 13 body, 14 to 15 titles. | Go under 11 px for anything a person must read. |
| Inter for sentences, JetBrains Mono for numbers, paths, code and small headings. | Set `system-ui` or `ui-monospace`. |
| Click area at least 24 x 24 px. | A bare 14 px icon as the whole click area. |

## 4. Colour

Only variables, so all themes work, light ones too.

| Variable | Use |
|---|---|
| `--bg` `--panel` `--bar` | page, panels and dialogs, bars |
| `--fg` `--muted` | text; notes and secondary text |
| `--line` `--line2` | hairlines; borders of popups, inputs and buttons |
| `--hover` `--sel` | row under the mouse; chosen row |
| `--accent` `--accent2` | the one main action, focus, the active item |
| `--work` `--ok` `--bad` | working (yellow), finished or passed (green), needs you, failed or dangerous (red) |

| Do | Don't |
|---|---|
| `background:var(--panel);color:var(--fg)` | `background:#1b1512;color:#eee` (unreadable parts in light themes) |
| Text contrast at least 4.5 to 1, in a dark and a light theme. | Lower the opacity of text that already uses `--muted`. |
| Colour plus a word, shape or count. | Colour alone to tell states apart. |

## 5. Icons

One set: the line icons in `P` in `web/icons.js`, drawn with `svg("name")` (24 grid, 1.7 line, round ends, current text colour). Menus use the same set; `web/tabs.js` picks the icon from the item's words. Sessions get theirs from `sessIcon(t)`: the agent's own mark, `agent` for other agents, `term` for a shell, `machine` for another computer. Sizes: 16 px in buttons, 14 px in the status bar, 15 px in menus.

| Icon | Means only |
|---|---|
| `side` | sessions panel |
| `folder` | file explorer, a folder |
| `files` / `file` | files list / one file |
| `git` | git changes |
| `search` | find |
| `plus` | new or add |
| `close` | close this. Never "delete". |
| `edit` | edit or rename |
| `more` | menu with more actions |
| `ext` | opens outside Chilli |
| `refresh` | load again |
| `bell` | alerts |
| `gear` | settings |
| `gauge` | an amount used (memory, context, plan) |
| `claude` / `codex` / `opencode` | that agent, in a session or a "new" command; never for Chilli's own features |
| `agent` / `term` | another agent / shell |
| `clip` | attach a file or its path |
| `awake` | the PC stays awake |

| Do | Don't |
|---|---|
| Reuse an icon with its meaning. Add a new one to `P` in the same style. | Emoji, icon fonts, coloured icons, letters as icons. |
| Icon alone only for: close, search, plus, settings, refresh, bell, more, the panel buttons and window buttons. | An icon alone for anything else. Add a word. |

## 6. Tooltips

Write a plain `title`. Chilli turns every `title` into the same tooltip: half a second delay, same look, on hover and on keyboard focus (`web/tips.js`). Never build your own.

| Do | Don't |
|---|---|
| What it does, a few words, then the shortcut: "File explorer (Ctrl+Shift+E)". | Repeat a visible label and add nothing. |
| Take the shortcut from the live key map: `keyName(CFG.keys.x)`. | Type a shortcut by hand; people can change them. |
| Icon-only button: `title` **and** `aria-label`. | Put something in a tooltip that a person must know. Show it. |
| On a shortened name or path, the full text. | More than two short lines. |

`node tests/test-ui-rules.js` fails when an icon-only button has no tooltip or name.

## 7. Buttons and dangerous actions

| Do | Don't |
|---|---|
| Use `pill`; one `pill go` per dialog: the main action. | Two highlighted buttons side by side. |
| Name the action: "Close session", "Delete workspace". | "OK", "Yes", "Submit". |
| Order: Cancel, then the action, right aligned. | Change the order between dialogs. |
| Ask before work is lost: say what is lost, use `pill danger`. | Ask before harmless or reversible things. |
| Say what happens next: "Sessions keep running". | Close, stop or send something as a side effect. |
| Anything that lets an agent or another device do more: its own switch and a visible sign while on. Off by default. The exceptions are agents that see, arrange, read and type; saying yes for the user stays off. | Turn it on together with something else. |

## 8. Panels, popups and dialogs

| Do | Don't |
|---|---|
| Reuse: `choose()` for a question, `#menu` for menus, the viewer for long lists. | A new overlay with its own look. |
| Title, close button, content, buttons at the bottom right. | A dialog without a visible way out. |
| Esc closes the top layer only. A click outside closes popups. | Lose typed text on Esc or a click outside. |
| Focus goes in when it opens and back to the terminal when it closes. | Take focus while the person types. |
| Scroll inside the panel; title and buttons stay visible. | Let a panel run off the window. |

Leave the title bar and status bar short: a chip there must be a live fact or a control used every day. When the status bar gets full, words are dropped step by step (`f1` to `f4` in `web/chilli.css`); give a new chip a place in those steps. A floating shadow uses `var(--shade)`.

New Settings pages land under "More", and rare rows of a page belong into `SettingsUi.more(page)`. Ask in the pull request before you add one to the first group (`MAIN` in `web/settings.js`).

## 9. Texts

Short words, "you", no blame, no jargon, no code names.

| Moment | Do | Don't |
|---|---|---|
| Empty | Say what will appear and how to start: "No launchers yet. Add one to start a session in one click." | "No data" |
| Loading | "Loading…" in the same place, only after 200 ms. | A blank panel, or a spinner over the whole window. |
| Error | What happened, then what to do: "Could not save notes.md. The file is read-only. Save it under another name." | "Error: EACCES", "Something went wrong" |
| Not possible | The reason: "Not a git folder". | Nothing at all. |

## 10. Toasts and alerts

| Do | Don't |
|---|---|
| Toast: one line about what you just did. `toast(text,"ok")` or `"err"`. | Use a toast for something a person must answer. |
| "Needs you" goes to the one list for it, plus one alert. | The same event in a toast, a popup and a badge. |
| Errors that need action stay on the screen where they happened. | An error only in a toast that disappears. |

## 11. Keyboard and focus

| Do | Don't |
|---|---|
| Real `<button>`, `<input>`, `<select>`. | A clickable `<div>` without `tabindex`, role and Enter. |
| Everything reachable with Tab, in reading order; the visible focus ring stays. | `outline:0` without a replacement. |
| Menus and lists: arrow keys, Enter, Esc. `#menu` has them already; for a new list call `listKeys(box, rowSelector, name)`. | New shortcuts that a shell or agent already uses (Ctrl+C, Ctrl+W, Ctrl+R ...). |
| Add a new shortcut to the key map and to the help data. | A shortcut nobody can find. |

## 12. Widths

Works at 400 and at 1440 px. No sideways scrolling, nothing cut off, no text over text.

| Do | Don't |
|---|---|
| Wrap rows; shorten names with "…" and give the full text as tooltip. | Fixed widths over 360 px. |
| At 400 px keep the main action and the close button on screen. | Hide the only way to reach something. |
| Try a 60-letter name and an empty name. | Test only with "test". |

## 13. Motion

| Do | Don't |
|---|---|
| 100 to 200 ms, fade or a small move, only to show where something came from. | Bounces, long slides, moving text. |
| Pulse only for "working" and "needs you". | Animate anything else that stays on screen. |
| Follow `prefers-reduced-motion`. | Make a person wait for an animation. |

## 14. Speed

| Do | Don't |
|---|---|
| Show the panel within 100 ms, then fill it. | Wait for data before anything appears. |
| Load a feature's script on first use, not at start. | Add to the start-up time or memory for a feature few people use. |
| Redraw only what changed; stop timers when a panel is closed. | Redraw a list on every line of terminal output. |
| Keep each piece of work under 50 ms so typing never stutters. | Work on the page for every key press. |
| Show at most a few hundred rows; more on scroll. | Build thousands of rows at once. |

## One-minute checklist for a new screen

1. Is there no other place that already shows this?
2. Would a stranger understand every word? Names as in section 2?
3. Only variables for colours? Looked at in a dark **and** a light theme?
4. 400 px and 1440 px, with a very long name and with nothing to show?
5. Tab, Enter and Esc work, the focus ring is visible, and focus returns to the terminal?
6. Every icon-only button has a tooltip and a name, with its shortcut?
7. Empty, loading and error texts say what to do?
8. Dangerous action: says what is lost, and asks once?
9. Opens within 100 ms, and does nothing while closed?
10. Help entry added (`web/help-data.js`), and `node tests/test-ui-rules.js` and `node tests/test-help.js` pass?
