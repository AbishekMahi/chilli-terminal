# Third-party notices

Chilli's own code is MIT (see [LICENSE](LICENSE)). The parts below are shipped with it. Full licence texts are in [licenses/](licenses/).

## In all downloads

| Component | Where | Licence | Text |
|---|---|---|---|
| xterm.js and its addons (fit, search, unicode11, web-links, webgl) | `web/lib/` | MIT | [xterm.js-MIT.txt](licenses/xterm.js-MIT.txt) |
| marked 18.4.2 | `web/lib/marked.js` | MIT | [marked-MIT.txt](licenses/marked-MIT.txt) |
| DOMPurify 3.5.1 | `web/lib/purify.js` | Apache-2.0 or MPL-2.0 | [DOMPurify](licenses/DOMPurify-Apache-2.0-or-MPL-2.0.txt) |
| highlight.js 11.13.0 | `web/lib/hljs.js` | BSD-3-Clause | [highlight.js](licenses/highlight.js-BSD-3-Clause.txt) |
| Inter (variable, latin) | `web/lib/ui/` | SIL Open Font License 1.1 | [Inter](licenses/Inter-OFL-1.1.txt) |
| JetBrains Mono (variable, latin) | `web/lib/ui/` | SIL Open Font License 1.1 | [JetBrains Mono](licenses/JetBrainsMono-OFL-1.1.txt) |
| Symbols Nerd Font Mono 3.5.1 (icons of styled prompts) | `web/lib/ui/nerd-symbols.woff2` | Fonts: SIL OFL 1.1 and MIT; icon sets: MIT, SIL OFL 1.1, Apache-2.0, CC BY 4.0, Unlicense | [all notices](licenses/SymbolsNerdFont.txt) |
| QR Code encoder: Chilli's own code, structure follows Project Nayuki's QR Code generator | `web/qr.js` | MIT | [QR](licenses/QR-Code-generator-MIT.txt) |

The symbols font is `SymbolsNerdFontMono-Regular.ttf` (SHA-256 `fe471e538392f51910faab985fa8e192a39dd3426125edd15b71b3680df0e749`) from `NerdFontsSymbolsOnly.tar.xz` (SHA-256 `01172f37db8543edb102e5cb5c64101c9f4686630804d49b419aa07b23a69996`) of the [Nerd Fonts 3.5.1 release](https://github.com/ryanoasis/nerd-fonts/releases/tag/v3.5.1), packed with `scripts/make-symbols-font.js` (WOFF2, no table changed; SHA-256 `6df5921650015777b0f9fc91f6b5da7de5d102616d38d3afd267c8b75d037392`). It holds Codicons (Microsoft), Devicons, Font Awesome Free (Fonticons), Font Awesome Extension, Font Logos, IEC Power Symbols, Material Design Icons (Pictogrammers), Octicons (GitHub), Seti UI, Pomicons, Powerline and Powerline Extra symbols, Weather Icons and glyphs of Hack. Logos in it are trademarks of their owners.

## Only in the Windows downloads

| Component | Licence | Text |
|---|---|---|
| Microsoft.Web.WebView2 SDK 1.0.4402.50 (`Core`, `WinForms`, `Wpf` DLLs and `WebView2Loader.dll`) | BSD-style, Microsoft | [licence](licenses/Microsoft.Web.WebView2-LICENSE.txt), [notice](licenses/Microsoft.Web.WebView2-NOTICE.txt) |
| .NET 8 runtime | MIT | [licence](licenses/dotnet-runtime-LICENSE.txt), [its own third-party notices](licenses/dotnet-runtime-THIRD-PARTY-NOTICES.txt) |
| .NET 8 Windows Desktop runtime (Windows Forms) | MIT | [licence](licenses/dotnet-windowsdesktop-LICENSE.txt) |

## Only in the Mac download

| Component | Licence | Text |
|---|---|---|
| .NET 10 runtime and the .NET bindings for macOS | MIT | [licence](licenses/dotnet-runtime-LICENSE.txt), [its own third-party notices](licenses/dotnet-runtime-THIRD-PARTY-NOTICES.txt) |

## Not part of Chilli

- Microsoft Edge WebView2 Runtime (part of Windows 11).
- The coding agents you run in Chilli (Claude Code, Codex, OpenCode and others) are separate programs with their own terms.
- **llama.cpp** by the ggml authors (MIT, [licence](licenses/llama.cpp.txt)) is downloaded only when you first use a built-in local model, from its official releases on github.com/ggml-org/llama.cpp.
- **cloudflared** by Cloudflare, Inc. (Apache-2.0) is downloaded only when you ask for a free address under Settings > Phone, from its official releases on github.com/cloudflare/cloudflared. Using it means accepting Cloudflare's terms (cloudflare.com/website-terms).

## Marks of the coding agents

The small Claude, OpenAI (Codex) and OpenCode marks in `web/` come from Simple Icons 16.41 (CC0-1.0, simpleicons.org). The marks are trademarks of Anthropic, OpenAI and OpenCode. Chilli shows them in one colour, only to say which program runs in a session or will be started. Chilli is not made or endorsed by these companies.

## Colour themes

Some built-in themes use the colour values of well-known palettes (for example Dracula, Nord, Gruvbox, Catppuccin, Solarized, Tokyo Night, Rosé Pine). The names belong to their authors; no endorsement is implied.
