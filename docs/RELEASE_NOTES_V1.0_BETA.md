# ServerPicker+ V1.0 Beta

Hey everyone!

I've been working on a modernized version of Server Picker X called **ServerPicker+**.

The idea is simple: give players more control over their preferred server regions, especially in games like **CS2** and **Deadlock**, where you can't always choose exactly where matchmaking puts you.

This can be particularly useful when you're playing with friends from different parts of the world and trying to find a better middle ground for everyone.

I've redesigned the interface, improved the preset system, added customizable settings, tactile UI sounds, latency history, network diagnostics, and several other quality-of-life improvements while keeping the application lightweight.

---

### What's new?

- Completely redesigned OLED black interface.
- Custom game artwork and interactive lighting effects.
- Support for CS2, Deadlock, Marathon, and THE FINALS (plus CS2 Perfect World).
- Improved server selection and presets (including Allow-list / Block-list previews and unsaved-edit prompts).
- Favorite server regions and latency history.
- Customizable interface sounds and appearance.
- Network diagnostics and safe recovery tools (preserving unrelated system/VPN firewall rules).
- Improved reliability, fail-closed firewall ownership, and clearer error handling.
- Optimized application resources and dependencies (`1.0.0-beta.1`).

---

### Downloads

- **`ServerPickerPlus-v1.0.0-beta.1-win-x64.zip`** — Portable Windows 10/11 (64-bit) build. Extract all files into a folder and run `ServerPickerPlus.exe` (requires Administrator rights to manage its Windows Firewall rules).
- **`ServerPickerPlus-v1.0.0-beta.1-linux-x64.tar.gz`** — Experimental portable Linux (64-bit) build using an isolated `SERVERPICKER_PLUS` `iptables` chain. Extract all files and launch via `./RunServerPickerPlus.sh`.
- **`SHA256SUMS.txt`** — SHA-256 verification checksums for both archives.

> See the **[Getting started guide](https://github.com/fahim-dskun/serverpicker-plus#getting-started)** for full installation instructions and SmartScreen/firewall notes.

---

### A note about Linux

I primarily use Windows, so I haven't been able to thoroughly test the Linux version across different distributions and desktop environments.

Linux support is currently experimental. If you're a Linux user or developer and notice anything that needs improving, feel free to open an issue or contribute to the project. I'll look into the feedback as development continues.

---

### This is a Beta

This is the first public beta release of ServerPicker+ (`1.0.0-beta.1` / `v1.0.0-beta.1`), and I'm sure there will still be things to improve.

I've tested the application myself on Windows—including fixing the earlier firewall rule description bug and verifying normal operation afterward—but feedback, suggestions, bug reports, and contributions are always welcome.

ServerPicker+ helps manage available server regions on your PC, though the game itself still determines the final matchmaking server.

### Verification Snapshot

- **Maintainer Windows Testing (`fahim-dskun`)**: Hands-on testing on Windows passed after fixing the Windows Firewall pipe-character metadata issue (`"1 of 1 server rule failed to apply."`) and related ownership/state/error fixes.
- **Automated Unit Tests**: `76 passed, 0 failed, 0 skipped` (mocked Windows/Linux firewall, ping, settings, audio, diagnostics, recovery, and SemVer versioning layers).
- **Linux Testing**: Built cleanly (`dotnet publish -r linux-x64`) and reviewed at source/unit-test level (`iptables` safety hardening); not yet verified across live Linux desktop distributions.

---

### Credits

A huge thanks to [**FN-FAL113**](https://github.com/FN-FAL113) for creating the original [**Server Picker X**](https://github.com/FN-FAL113/server-picker-x) project, which made ServerPicker+ possible.

ServerPicker+ is an unofficial, independently maintained open-source fork of Server Picker X, licensed under **GNU GPL v3.0** ([`LICENSE`](https://github.com/fahim-dskun/serverpicker-plus/blob/main/LICENSE)) and not affiliated with Valve, Bungie, or Embark Studios.
