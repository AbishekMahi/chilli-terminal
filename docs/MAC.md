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

The real app, in a window that nobody sees and with data of its own:

```sh
CHILLI_TEST_BUILD=1 scripts/build-mac.sh /tmp/chilli-test   # never install or share this build
node scripts/run-window-tests-mac.js "/tmp/chilli-test/Chilli Terminal.app"
```

GitHub runs it too, in the Mac part of `release.yml`, which can be started by hand.

## What differs from Windows

| Part | Windows | Mac |
|---|---|---|
| Window | WinForms and WebView2 (`app/Ui*.cs`) | AppKit and WKWebView (`app-mac/UiMac.cs`) |
| Terminal | ConPTY (`app/Pty.cs`) | Unix pty (`app-mac/MacPty.cs`, `app-mac/native/`) |
| Localhost preview | WebView2 (`app/PreviewPane.cs`) | WKWebView (`app-mac/MacPreviewPane.cs`). The rules, the list of previews and the calls of agents are shared. What differs for the user: [BROWSER.md](BROWSER.md#what-differs-on-a-mac) |
| "Open with Chilli" on folders | Explorer menu, switch in Settings | Finder service, switch in System Settings. Not on the empty background of a folder |
| Default terminal | Windows Settings decides which terminal opens; Chilli cannot be chosen there yet | Settings > System: script files, programs and `ssh://` links, asked before anything runs |
| Free memory button | yes | no: nothing to gain (numbers in `app/Mem.cs`). Measure with `scripts/measure-ram-mac.sh` |
| Notifications | tray pop-up and taskbar flash | macOS notification with sound, and one Dock bounce |
| Data | `%APPDATA%\Chilli`, `%LOCALAPPDATA%\Chilli` | `~/Library/Application Support/Chilli` |
| Updates | installed from inside the app; the session host moves to the new version with "Finish update" | installed from inside the app; the session host runs from a copy of the app in the data folder |

Shared code asks `Os.Mac` for a difference in logic, and uses `#if MAC` only for calls into macOS. `web/os.js` changes words and shortcuts for the Mac.

`scripts/package-mac.sh` makes the zip for a release.
