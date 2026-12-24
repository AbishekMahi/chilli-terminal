# Chilli with Homebrew

What people type once it is online:

    brew install --cask abishekmahi/chilli/chilli-terminal

To put a version online:

1. Publish the release on GitHub ([packaging/README.md](../README.md)).
2. Copy `chilli-terminal.rb.in` to `Casks/chilli-terminal.rb` in the public repository `AbishekMahi/homebrew-chilli`.
3. Replace `@VERSION@`, and `@SHA256@` with the checksum of the Mac file in `SHA256SUMS.txt`.

`scripts/package-mac.sh` fills in the cask file too, but for the zip it has just built itself, which has another checksum than the one on GitHub.

The official Homebrew list only takes apps with a paid Apple signature. The cask is only for Macs with Apple silicon.
