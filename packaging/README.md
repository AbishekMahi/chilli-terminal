# Packages

How a version gets from this repository to the people who use it.

## Release

1. Set the same version in `app/Chilli.csproj`, `app-mac/Chilli.Mac.csproj` (two places), `tools/chilli-cli/chilli-cli.csproj` and `tools/setup/Setup.csproj`, and write its section in `CHANGELOG.md`. `node packaging/release-notes.js` says what does not match.
2. Optional: start **Actions > Release > Run workflow**. It builds everything and publishes nothing.
3. Push the tag `v<version>`. GitHub builds Windows and Mac and creates a **draft** release.
4. Download the files from the draft, try them, then press **Publish**. Chilli offers only published releases as updates.

| File | For |
|---|---|
| `Chilli-<version>-Setup.exe` | Windows, installed. The updater in Chilli loads this file. |
| `Chilli-<version>-win-x64.zip` | Windows, without installing |
| `Chilli-<version>-mac-arm64.zip` | Macs with Apple silicon |
| `SHA256SUMS.txt` | Checksums. The updater refuses a file that does not match. |
| `Chilli-<version>-packages.zip` | The Homebrew cask and the winget manifests of this release, for the maintainer |

`windows/slim.targets` names the runtime files that the Windows download leaves out.

## Package managers

`make-packages.js` writes the Homebrew cask and the winget manifests from the checksums of a release. How to publish them: [docs/PACKAGING.md](../docs/PACKAGING.md).
