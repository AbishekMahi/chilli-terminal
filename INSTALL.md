# Installing Chilli Terminal

Download only from the [releases page](https://github.com/AbishekMahi/chilli-terminal/releases) of this project.

| System | File |
|---|---|
| Windows 10 (version 1809 or later) or Windows 11 | [Chilli-Windows-Setup.exe](https://github.com/AbishekMahi/chilli-terminal/releases/latest/download/Chilli-Windows-Setup.exe) |
| Windows, without installing | [Chilli-Windows-portable.zip](https://github.com/AbishekMahi/chilli-terminal/releases/latest/download/Chilli-Windows-portable.zip) |
| Mac with Apple silicon, macOS 13.3 or later | [Chilli-Mac.zip](https://github.com/AbishekMahi/chilli-terminal/releases/latest/download/Chilli-Mac.zip) |

Windows 10 has not been tested. There is no version for Intel Macs or Linux.

- [Check the download](#check-the-download)
- [Windows](#windows)
- [Mac](#mac)
- [If something is missing](#if-something-is-missing)

## Check the download

Each release has a file `SHA256SUMS.txt`. In PowerShell, in your Downloads folder:

```powershell
Get-FileHash .\Chilli-Windows-Setup.exe -Algorithm SHA256
```

On a Mac, in Terminal:

```sh
shasum -a 256 ~/Downloads/Chilli-Mac.zip
```

The code must match the line for that file in `SHA256SUMS.txt`. Capital or small letters do not matter. If it does not match, delete the download.

A match means that you have the file that was published. It does not prove by itself that a program is safe.

## Windows

### Install

**With Setup:** open the file and click **Install**. Chilli is installed for your account only and needs no administrator rights. You find it in the Start menu.

**With the zip:** right-click it, choose **Extract All**, pick a folder you will keep, then open **Chilli.exe** in it.

### "Windows protected your PC"

Chilli is not signed with a paid certificate, so Windows does not know who published it and may show this blue box. It does not mean that something harmful was found, and it does not mean that the file is fine.

If you downloaded the file from the releases page and the code matched, click **More info**, check the file name, then **Run anyway**. If you are not sure, do not run it. You can read the source code first, or build Chilli yourself.

On a work computer your company may not allow this. Ask your IT team.

### Smart App Control

Some Windows 11 computers have Smart App Control turned on. It blocks unsigned programs that it does not know, and has no "Run anyway". Chilli will probably not run there. You can see the setting under Windows Security > App & browser control > Smart App Control. We do not suggest turning it off, because it protects your whole computer.

### Update

When a new version is out, Chilli downloads it in the background. Click **Restart to update** in the status bar: Chilli checks the file, installs it and opens its window again. Your sessions keep running.

**Settings > Updates** lists all versions. You can install an older one there too, and switch off the daily check or the download ahead of time.

If **Finish update** appears in the status bar, the background part is still the older version. Restarting it **ends the open sessions**: they open again in the same folders and Claude Code continues its conversation, but anything that was running stops. Click it to see which sessions that would be, or wait until you have closed them.

If you use the zip, you can also unpack the new version into a new folder and start it there. Never unpack it over a running copy. An update from inside the app installs Chilli for your account and does not change the unpacked folder.

### Remove

**Installed with Setup:** Windows Settings > Apps > Chilli > Uninstall. It asks before it ends running sessions and before it deletes your settings.

**Unpacked from the zip:**

1. If you turned on "Open with Chilli" for folders (Settings > System), turn it off.
2. Run **Quit and end all sessions** from the command palette.
3. Delete the folder.
4. To remove your settings as well, delete `%APPDATA%\Chilli` and `%LOCALAPPDATA%\Chilli`.

## Mac

### Install

1. Open the zip and move **Chilli Terminal** into Applications.
2. Open it. macOS stops it the first time, because Chilli has no paid Apple signature.
3. Go to System Settings > Privacy & Security and click **Open Anyway**. Do this only if you downloaded the file from the releases page.

**With Homebrew:** `brew install --cask abishekmahi/tap/chilli-terminal`, then steps 2 and 3.

You can also [build it yourself](docs/MAC.md). An app you built on your own Mac opens without this step.

### Update

**Restart to update** in the status bar. Your sessions keep running. Coming from 1.6.0 or earlier: choose **Quit and end all sessions** in Chilli, then put the new app over the old one, once. Claude Code sessions continue their conversation when you open Chilli again.

### Remove

**Installed with Homebrew:** choose **Quit and end all sessions**, then run `brew uninstall --cask chilli-terminal`. Your settings stay; add `--zap` to remove them too.

**Installed from the zip:** choose **Quit and end all sessions**, delete Chilli Terminal from Applications, and delete `~/Library/Application Support/Chilli` if you do not want to keep your settings.

## If something is missing

- **The window stays empty or shows an error on Windows:** install the free [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) from Microsoft. Windows 11 normally has it.
- **The start page says that an agent is not installed:** Chilli does not contain agents. It shows the install command of the agent's maker. Install it, then press **Try again**.
- **No numbers for context and plan use:** they need [Node.js](https://nodejs.org).

Chilli does not remove or change your agents, their sign-in or your project files.
