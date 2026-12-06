# ServerPicker+ on macOS

## Install
1. Download `ServerPickerPlus-<version>-macos-arm64.dmg` (Apple Silicon) or `-x64.dmg` (Intel) from the Releases page / the *macOS DMG* workflow artifacts.
2. Open the DMG and drag **ServerPicker+** into **Applications**.
3. The app is ad-hoc signed, not notarized. On first launch, right-click the app → **Open** → **Open**.
   If macOS still refuses: `xattr -dr com.apple.quarantine /Applications/ServerPicker+.app`.

## How blocking works on macOS
Windows uses Windows Firewall rules and Linux uses an iptables chain. On macOS the app uses the built-in
**pf** packet filter, inside a single anchor named `com.apple/serverpicker.plus`. macOS's stock `/etc/pf.conf`
already evaluates `com.apple/*` anchors, so your system firewall config is never edited.

- Each block/unblock action rewrites that anchor in **one** `pfctl` call, so you get at most one admin prompt per action
  (the standard macOS password / Touch ID dialog). If `sudo` is already authorised the prompt is skipped.
- Relay IPs are dropped in both directions (`block drop quick ... from <ip> to any` and `from any to <ip>`).
- pf rules do not survive a reboot (same as the Linux iptables behaviour); the app notices and shows everything as unblocked.
- *Reset firewall* flushes only the ServerPicker+ anchor. Manual check: `sudo pfctl -a com.apple/serverpicker.plus -sr`.

## Build the DMG yourself (on a Mac)
```bash
brew install --cask dotnet-sdk   # or install .NET 10 SDK from dotnet.microsoft.com
scripts/macos/build-dmg.sh arm64  # or x64; output lands in dist/
```
CI does the same on a macOS runner: `.github/workflows/macos-dmg.yml`.
