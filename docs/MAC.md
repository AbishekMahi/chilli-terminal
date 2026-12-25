# Building Chilli on a Mac

The Mac app is in `app-mac/`. It uses the same page (`web/`) and most of the same C# code (`app/`) as Windows.

## What you need

- macOS 13.3 or later on Apple silicon
- Xcode
- the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then `dotnet workload install macos`
- Node.js for the page tests and the built-in manual

You do not need an Apple developer account. The app is signed for your own Mac only.

## Build and install

```sh
scripts/install-mac.sh          # builds Chilli and puts it into Applications
scripts/install-mac.sh --wait   # builds now, installs as soon as you quit Chilli
scripts/build-mac.sh            # only builds, into dist/mac.noindex
```

Installing replaces the program that holds your sessions, so the script refuses while Chilli is running unless you use `--wait`.

## Test

```sh
node scripts/test-mac.js        # C# tests
node tests/test-help.js         # one page test; the others are tests/test-*.js
```

`tests/cs/mac-skip.txt` lists the C# tests that are about Windows only, each with its reason. Page tests named `*-ui.js` need a Windows desktop.

`CHILLI_TEST_BUILD=1 scripts/build-mac.sh <folder>` makes a build that a test script can look into. Never install or share that one.

## What differs from Windows

| Part | Windows | Mac |
|---|---|---|
| Window | WinForms and WebView2 (`app/Ui*.cs`) | AppKit and WKWebView (`app-mac/UiMac.cs`) |
| Terminal | ConPTY (`app/Pty.cs`) | Unix pty (`app-mac/MacPty.cs`, `app-mac/native/`) |
| Localhost preview | WebView2 (`app/PreviewPane.cs`) | WKWebView (`app-mac/MacPreviewPane.cs`). The list of previews is shared (`app/PreviewList.cs`). Agents cannot read it yet. |
| Data | `%APPDATA%\Chilli`, `%LOCALAPPDATA%\Chilli` | `~/Library/Application Support/Chilli` |
| Updates | installed from inside the app | the app opens the download page |

Shared code asks `Os.Mac` for a difference in logic, and uses `#if MAC` only for calls into macOS. `web/os.js` changes words and shortcuts for the Mac.

`scripts/package-mac.sh` makes the zip for a release.
