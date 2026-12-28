# Publishing to Homebrew and winget

For the maintainer. Nothing here happens by itself: the release workflow only makes the files.

| System | With | Where it is published | What it installs |
|---|---|---|---|
| Mac | Homebrew cask `chilli-terminal` | your own tap, `AbishekMahi/homebrew-tap` | the Mac zip |
| Windows | winget `AbishekMahi.Chilli` | [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) | `Chilli-<version>-Setup.exe` |

The official Homebrew list does not take apps that fail Gatekeeper ([Acceptable Casks](https://docs.brew.sh/Acceptable-Casks)), and asks more stars of a project that its owner submits ([Package Acceptance Policy](https://docs.brew.sh/Package-Acceptance-Policy)). Your own tap has no such rules.

## The files

Each draft release has `Chilli-<version>-packages.zip`. **Publish the release first**: the addresses in the files work only then.

```bash
version=1.2.3
gh release download "v$version" -R AbishekMahi/chilli-terminal -p "Chilli-$version-packages.zip"
unzip "Chilli-$version-packages.zip" -d packages
```

To make them again from a release, on any system with Node.js (a download that lies beside `SHA256SUMS.txt` is checked against it):

```bash
gh release download "v$version" -R AbishekMahi/chilli-terminal -p SHA256SUMS.txt
node packaging/make-packages.js "$version" SHA256SUMS.txt --out packages
```

## Homebrew

Once, create the tap. The name must start with `homebrew-` ([how to](https://docs.brew.sh/How-to-Create-and-Maintain-a-Tap)):

```bash
gh repo create AbishekMahi/homebrew-tap --public --add-readme
git clone https://github.com/AbishekMahi/homebrew-tap.git
```

For each release, from the folder that holds `packages` and `homebrew-tap`:

```bash
mkdir -p homebrew-tap/Casks
cp packages/homebrew/Casks/chilli-terminal.rb homebrew-tap/Casks/
git -C homebrew-tap add Casks/chilli-terminal.rb
git -C homebrew-tap commit -m "chilli-terminal $version"
git -C homebrew-tap push
```

Then try it on a Mac, with Chilli closed:

```bash
brew update
brew install --cask abishekmahi/tap/chilli-terminal
brew audit --cask --strict --online abishekmahi/tap/chilli-terminal
```

The full name also tells Homebrew that you trust this one cask ([Tap Trust](https://docs.brew.sh/Tap-Trust)). If Chilli is already in Applications, add `--adopt`.

What people type:

```bash
brew install --cask abishekmahi/tap/chilli-terminal   # install
brew upgrade --cask chilli-terminal                   # update, with Chilli closed
brew uninstall --cask chilli-terminal                 # remove; settings stay
brew uninstall --zap --cask chilli-terminal           # remove the settings too
```

- macOS stops the first start, as with the zip. The cask says what to do. It never removes the quarantine mark.
- Chilli updates itself, and the cask says so (`auto_updates`). `brew upgrade` leaves an app that is already new enough alone.
- `brew` refuses to replace or remove Chilli while it is open. Sessions in the background keep running; end them first with **Quit and End All Sessions** if you remove Chilli.
- Homebrew cannot ask for macOS 13.3, only for 13 (Ventura).

## winget

For each release, on Windows. Unzip the packages file, then check the manifests in PowerShell:

```powershell
$version = "1.2.3"
$from = "packages\winget\manifests\a\AbishekMahi\Chilli\$version"
winget validate --manifest $from
# once, in a PowerShell started as administrator
winget settings --enable LocalManifestFiles
winget install --manifest $from
winget uninstall --id AbishekMahi.Chilli
```

Then open the pull request. One version per pull request:

```powershell
# once: your fork, cloned next to the packages folder
gh repo fork microsoft/winget-pkgs --clone -- --depth 1

git -C winget-pkgs fetch --depth 1 upstream master
git -C winget-pkgs checkout -b "chilli-$version" upstream/master
$to = "winget-pkgs\manifests\a\AbishekMahi\Chilli\$version"
New-Item -ItemType Directory -Force $to | Out-Null
Copy-Item "$from\*" $to
# the repository's own test in Windows Sandbox
.\winget-pkgs\Tools\SandboxTest.ps1 $to
git -C winget-pkgs add manifests/a/AbishekMahi
git -C winget-pkgs commit -m "New version: AbishekMahi.Chilli version $version"
git -C winget-pkgs push -u origin "chilli-$version"
gh pr create --repo microsoft/winget-pkgs --web
```

The first pull request asks you to sign Microsoft's contributor agreement. Their checks install the program and scan it ([validation](https://github.com/microsoft/winget-pkgs/blob/master/doc/Validation.md)). Chilli is not signed, so a scanner may object; nobody knows before the first try.

- Setup installs for one user, without administrator rights. `--quiet` leaves running sessions and an open window alone.
- `winget upgrade --all` leaves Chilli to its own updater (`RequireExplicitUpgrade`). `winget upgrade --id AbishekMahi.Chilli` updates it.
- `winget uninstall` refuses while Chilli or its sessions run, and keeps the settings.

## Scoop: not yet

Scoop unpacks the zip into its own folder, but **Restart and update** in such a copy installs a second Chilli with Setup, and Scoop goes on to think that the old one is in use. Scoop can come when Chilli knows that Scoop looks after a copy and offers no update of its own there.
