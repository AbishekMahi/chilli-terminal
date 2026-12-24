# Brand

The product is **Chilli Terminal**, in short **Chilli**. The mark is a dark tile with an orange to red border, a white `>_` and a red chilli.

Use the files as they are. Please do not redraw, recolour, stretch or rotate them, and do not propose another logo.

## Which file

All files are in `assets/branding/`.

| Folder | Use |
|---|---|
| `github/` | Header of the README and the social preview |
| `app-icons/` | Icons for the app, the taskbar and the tray (`.ico` and `.png`) |
| `icon/` | The icon alone as SVG, also in one colour and for light backgrounds |
| `logo/` | Icon and name, horizontal (first choice) or stacked |
| `wordmark/` | The name alone |
| `web/` | Favicon, avatar, splash |
| `source/` | Original artwork |

Take a `-dark` file for dark backgrounds, `-light` for light ones, and `-mono-*` only where colour is not possible.

## Which art at which size

| Size | Art |
|---|---|
| 16 and 24 px | the simplified art, `icon/chilli-icon-small-16.svg` |
| 20 to 28 px in the page | `web/assets/logo-small.svg` |
| 32 px and up | the full artwork |

In the app: title bar and status bar 20 px, phone page header 22 px, help header 28 px, tour card 16 px (`web/assets/logo-16.svg`). `app/WindowIcon.cs` picks the window and taskbar icon for the screen's scale from `web/assets/app.ico`.

Smallest height for the horizontal logo is 64 px, for the stacked one 120 px. Below that, use the icon. Leave a quarter of the icon's height free on every side.

## Colours

| Name | Hex | Use |
|---|---|---|
| Red | `#FF4D4D` | end of the border, dots on the i |
| Orange | `#FF8A00` | start of the border, accent |
| Light orange | `#FFB347` | highlights |
| Background | `#0B0D12` | dark backgrounds |
| Surface | `#1A1F2B` | cards |
| Text | `#F6F1E9` | text on dark |
| Text on light | `#14161C` | text on light |

The theme "Chilli Brand" uses these colours. Code in the page uses the CSS variables from [UI-RULES.md](UI-RULES.md), never these values.

## Names of other companies

The marks of Claude, OpenAI and OpenCode belong to their owners. Chilli shows them in one colour, only to say which program runs in a session. Do not use them for Chilli's own features.
