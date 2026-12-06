<div align="center">

  <img src="docs/branding/README-banner.png" alt="ServerPicker+ — Your game. Your servers. Your choice." width="100%" />

  <br />
  <br />

  <a href="https://github.com/fahim-dskun/serverpicker-plus/releases">
    <strong>Download ServerPicker+ V1.0 Beta for Windows &amp; Linux (Experimental)</strong>
  </a>

  <br />
  <br />

  <a href="https://github.com/fahim-dskun/serverpicker-plus/releases"><img src="https://img.shields.io/github/v/release/fahim-dskun/serverpicker-plus?include_prereleases" alt="Latest Beta Release" /></a>
  <img src="https://img.shields.io/badge/platforms-Windows%20%7C%20Linux-181818" alt="Supported Platforms: Windows and Linux" />
  <a href="LICENSE"><img src="https://img.shields.io/github/license/fahim-dskun/serverpicker-plus" alt="GPL-3.0 License" /></a>
  <a href=".github/workflows/build-and-test.yml"><img src="https://github.com/fahim-dskun/serverpicker-plus/actions/workflows/build-and-test.yml/badge.svg" alt="Build and Test" /></a>

</div>

---

# ServerPicker+

**Your game. Your servers. Your choice.**

Tired of getting matched into servers you don't want to play on?

Games like Counter-Strike 2 and Deadlock don't always give you the freedom to choose exactly where you want to play. It can be especially frustrating when you're queueing with friends from different parts of the world and matchmaking puts everyone on a server that feels fine for one person and awful for everyone else.

**ServerPicker+** helps you take more control over which server regions your game can reach. Whether you want to avoid distant regions, aim for a better middle ground with friends, or save your favorite setups so you don't have to reconfigure anything before every session, it puts everything in one clean window.

Built on the original **Server Picker X** by [FN-FAL113](https://github.com/FN-FAL113/server-picker-x), ServerPicker+ introduces a redesigned interface, easier custom presets, interactive server cards, network diagnostics, recovery tools, interface sound feedback, and quality-of-life improvements.

It is free, open-source, and available for **Windows** and **Linux (experimental)** PCs.

> **Important to know up front:** ServerPicker+ works by managing access to game relay regions on your own computer. It **cannot force** a game's matchmaking system to pick one exact server, guarantee lower ping, or promise faster queues—especially if you block too many regions at once.

---

## Screenshots

*Note: The screenshots below come from ServerPicker+'s interactive UI preview mode using simulated server and firewall data so host settings remain untouched.*

| Choose Your Game (Spotlight Hover) | CS2 Server Dashboard |
| :---: | :---: |
| ![Four-game selection screen in ServerPicker+ showing Counter-Strike 2, Deadlock, Marathon, THE FINALS, and CS2 Perfect World](docs/screenshots/03_game_picker_hovered.png) | ![CS2 server list in ServerPicker+ showing latency, packet loss, ping history, shared relay indicator, and firewall status pills](docs/screenshots/04_dashboard_cs2.png) |

| Saved Presets Editor | Network Diagnostics & Safe Repair |
| :---: | :---: |
| ![Presets view showing saved server configurations, Allow/Block toggle checkboxes, and Save Server Changes controls](docs/screenshots/07_presets_view.png) | ![Network Diagnostics showing Internet, DNS, Gateway, Steam API, Firewall status, and Safe Repair tools](docs/screenshots/10_network_diagnostics.png) |

<details>
<summary>More screenshots: Appearance Settings, Tactile Audio, and Recovery</summary>

| Appearance & Spotlight Settings | Tactile Audio Settings | Safe Recovery |
| :---: | :---: | :---: |
| ![Appearance settings with list density, spotlight toggle, glow intensity slider percentage readout, and reduced motion](docs/screenshots/08_settings_appearance.png) | ![Audio settings with sound toggle, 30 percent default volume slider, Preview Sound button, and Restore Defaults](docs/screenshots/09_settings_audio.png) | ![Recovery screen with impact preview, scoped firewall cleanup options, and session activity log](docs/screenshots/11_recovery.png) |

</details>

---

## Why use ServerPicker+?

### Playing with friends in different locations
If you live on the US West Coast and your friend lives on the East Coast—or across two different countries—one person often ends up stuck on 100+ ms ping while the other plays on 20 ms. By blocking the extremes on each side and leaving a central region open (for example, Chicago for NA friends, or Frankfurt/Vienna for parts of Europe), you can help push matchmaking toward a mutually playable middle ground.

Keep in mind that ServerPicker+ doesn't measure your friends' connections for you or automatically calculate a midpoint—it simply lets each player limit which relay regions their own computer can reach, while your ISP routing and the game's matchmaker decide the final server.

### Avoiding unwanted server regions
Sometimes a game puts you into faraway regions late at night, routes you through a congested relay, or drops you into lobbies where language barriers make communication hard. ServerPicker+ lets you inspect latency and packet loss to each listed region and block the ones you'd rather skip.

### Saving preferred configurations
Instead of scrolling through a long server list every time you switch games or play with a different group of friends, you can save reusable presets:
- A solo ranked setup keeping only your lowest-ping local servers open
- A squad-night setup tuned around where your regular party lives
- Separate presets for CS2, Deadlock, Marathon, or THE FINALS

### Checking connection issues in one place
If pings look strange or servers aren't loading, the built-in **Network Diagnostics** screen gives you a quick snapshot of your internet connection, DNS resolution, router gateway, Steam API reachability, and potential conflicts before you start tweaking anything else.

---

## Supported games

ServerPicker+ uses the game server and relay definitions originally established in Server Picker X (powered by Valve's Steam Datagram Relay network):

| Game | Notes | Target Network |
| :--- | :--- | :--- |
| **Counter-Strike 2** | Main global relay list (`China` relays excluded by default) | Steam Datagram Relay (App ID `730`) |
| **Counter-Strike 2 (Perfect World)** | Alternative setup listing mainland China relay clusters | Steam Datagram Relay (App ID `730`) |
| **Deadlock** | Global Steam Datagram Relay locations | Steam Datagram Relay (App ID `1422450`) |
| **Marathon** | Global Steam Datagram Relay locations | Steam Datagram Relay (App ID `3065800`) |
| **THE FINALS** | Global Steam Datagram Relay locations | Steam Datagram Relay (App ID `2073850`) |

**What is Steam Datagram Relay (SDR)?**
Rather than letting players connect straight to a game server's private IP address, these games route traffic through Valve's public relay points around the world. ServerPicker+ manages access to those public relay regions on your PC. Because SDR can re-route traffic between available relays when needed, blocking one region makes it unavailable to your machine, though the game still chooses among whatever unblocked regions remain.

*ServerPicker+ is an independent open-source utility and is not affiliated with or endorsed by Valve Corporation, Bungie, Embark Studios, or any game publisher.*

---

## What's new in ServerPicker+?

The original **Server Picker X** by `FN-FAL113` already provides the core idea: cross-platform Windows and Linux server blocking, ping/packet-loss checks, server clustering, presets, localization, and SDR support for CS2, Deadlock, Marathon, THE FINALS, and CS2 Perfect World.

**ServerPicker+ V1.0 Beta** (`1.0.0-beta.1`) keeps that foundation intact and builds a thoroughly modernized desktop experience on top of it:

### Completely redesigned interface
- Pure OLED black layout designed to be easy on the eyes in dark rooms
- Visual four-game picker right at launch, plus CS2 Perfect World clearly accessible underneath
- Left navigation rail (`Servers`, `Presets`, `Settings`, `Switch Game`) and responsive layouts for smaller windows
- Original ServerPicker+ logo, application icon, and light/dark-aware tray icon

### Interactive server selection
- Cursor-following spotlight highlight along card borders and crisp selection outlines
- Clear distinction between *selecting a row to work with* and *whether that region is currently Blocked or Unblocked*
- Adjustable glow intensity (`10%–100%`), optional subtle game-specific lighting (off by default), and a **Reduced Motion** toggle

### Easier custom presets
- Save your current selection as either an **Allowed** list ("keep these open, block everything else") or a **Blocked** list ("block these, allow everything else") with an instant server-count preview
- Edit presets directly, rename, duplicate, search, and import or export JSON backups
- Unsaved-change detection warns you before leaving a modified preset, with **Save & Continue**, **Discard Changes**, or **Revert Changes**
- Optional **Restore Last Preset on Startup**

### Improved server information
- Best latency (`ms`), packet loss (`%`), tiny recent latency history sparkline, and a clear `—` placeholder whenever a region hasn't responded yet
- Automatic **Low Ping** badges and a one-click **Low-Ping Preset** preview that filters out stale measurements and high packet loss while favoring steady pings
- Pin favorite regions to the top, search by city/region/code, switch between **Comfortable** and **Compact** row spacing, and see **Shared Relay** badges when blocking another game also covers the same relay IP

### Tactile interface sounds
- Distinct, restrained sound cues when clicking buttons, picking a game, toggling server checkboxes, switching sections, flipping settings switches, finishing an operation, or hitting an error
- Audio feedback reliability fixed for interactive desktop playback on both Windows and Linux
- Adjustable volume slider (`30%` default) with live percentage readout, **Preview Sound** button, **Restore Defaults (30%)**, and instant muting (`0%` or switch OFF = silence)

### System tray and closing behavior
- Choose whether clicking `X` exits cleanly or minimizes ServerPicker+ to the system tray (on supported desktops)
- Optional cleanup-on-exit, plus an interactive exit confirmation if active blocks are still enabled
- Startup warning banner if rules from a previous session (or earlier Server Picker X rules) are still active on your PC

### Modern settings
- Instant settings search box to jump straight to General, Appearance, Audio, Diagnostics, Recovery, or About
- Full control over animations, close behavior, startup game/preset memory, update checks, render mode, and interface language *(note: newer ServerPicker+ interface strings use English cleanly when a non-English dictionary doesn't define them)*

### Network Diagnostics
Dedicated troubleshooting inside **Settings → Diagnostics**—separated clearly between read-only checks and actions that touch your network:
- **Read-only checks**: Network adapter connection, DNS resolution, default router gateway reachability, Steam SDR API availability, system firewall status, count of active ServerPicker+ / legacy rules, potential VPN or policy conflict hints, and diagnostic text report export
- **User-triggered actions**: **Flush DNS Cache** (briefly clears local DNS cache), **Repair ServerPicker+ Firewall State** (cleans only rules created by ServerPicker+), and direct buttons that open Windows Adapter Settings, the OS Troubleshooter, or the official Windows Network Reset screen (with a clear warning first)

### Recovery and cleanup
Built for peace of mind:
- **Application-scoped cleanup only**: Every rule created by ServerPicker+ is tagged and isolated, so clicking **Unblock All (This Game)**, **Clean Up Rules (All Games)**, or **Reset ServerPicker+** never resets your whole Windows Firewall or touches your VPN, work, or other application rules
- Automatic pre-reset backup before clearing settings or caches, with presets kept safe unless you explicitly check the box to delete them
- Can inspect and clean up app-owned rules even while offline

### Reliability improvements
- Firewall rule status (`Blocked`, `Unblocked`, `Partial Block`, `Unknown`) is verified directly against system firewall state instead of guessing from ping failures
- Pings are cancellation-safe so stale results from an earlier refresh never overwrite fresh ones
- Settings save atomically to per-user app data so unexpected crashes don't corrupt your presets

---

## Getting started

> **For players:** You do **not** need Git, Visual Studio, or source code! Just download the ready-to-run release archive for your operating system below.

### Windows (10 / 11, 64-bit)

1. Open the **[ServerPicker+ Releases](https://github.com/fahim-dskun/serverpicker-plus/releases)** page.
2. Download **`ServerPickerPlus-v1.0.0-beta.1-win-x64.zip`**. *(Optional: verify its checksum against `SHA256SUMS.txt`.)*
3. Right-click the ZIP file → **Extract All...** and extract the **entire folder** somewhere permanent (for example, `Documents\ServerPickerPlus\`).
   > Keep **`ServerPickerPlus.exe`**, the accompanying **`.dll` files** (`av_libglesv2.dll`, `libHarfBuzzSharp.dll`, `libSkiaSharp.dll`), and **`ServerDefinitions.json`** together in the same folder—moving the `.exe` out by itself will prevent the app from opening.
4. Double-click **`ServerPickerPlus.exe`**.
5. Approve the Windows **User Account Control (UAC)** prompt. ServerPicker+ needs administrator permission solely so it can add and remove its own Windows Firewall rules.
   > **SmartScreen notice:** Because ServerPicker+ V1.0 Beta is an independent open-source project without a paid code-signing certificate, Windows SmartScreen may show an *"Unknown publisher"* prompt on first run. Only proceed after verifying you downloaded directly from the official `fahim-dskun/serverpicker-plus` Releases page and checked `SHA256SUMS.txt`.

### Linux (64-bit, `iptables` — Experimental)

> **A note for Linux users:** Linux support is still experimental. The Linux version has been built successfully, but I primarily use Windows and haven't been able to thoroughly test it across different Linux distributions and desktop environments. If you're a Linux user or developer, feedback, bug reports, and contributions are welcome. If you encounter an issue, feel free to open a GitHub issue or submit a pull request, and I'll look into it.

1. Open the **[ServerPicker+ Releases](https://github.com/fahim-dskun/serverpicker-plus/releases)** page.
2. Download **`ServerPickerPlus-v1.0.0-beta.1-linux-x64.tar.gz`**.
3. Extract the archive into a folder (`tar -xzf ServerPickerPlus-v1.0.0-beta.1-linux-x64.tar.gz`) keeping **`ServerPickerPlus`**, **`libHarfBuzzSharp.so`**, **`libSkiaSharp.so`**, **`ServerDefinitions.json`**, and **`RunServerPickerPlus.sh`** together.
4. Make the launcher script executable if needed and run it:
   ```bash
   chmod +x RunServerPickerPlus.sh
   ./RunServerPickerPlus.sh
   ```
   Using `RunServerPickerPlus.sh` keeps your desktop session environment working (for tray icons and opening links) while handling executable permissions and `iptables` elevation.
5. **Linux requirements & notes:**
   - Standard **`iptables`** with `sudo` access is required to apply or clear server blocks (distributions using `nftables`-only setups without `iptables-nft` compatibility or immutable OS sandboxes are not supported out of the box).
   - **Audio (optional):** Tactile UI sounds look for `pw-play` (PipeWire), `paplay` (PulseAudio), or `aplay` (ALSA). If none are installed, ServerPicker+ still works silently and notes it in Audio settings.
   - **System tray:** Uses StatusNotifierItem / AppIndicator on GNOME/KDE; minimal window managers without tray support fall back to normal window minimizing.

### Using ServerPicker+ (Quick workflow)

*Only apply network changes on computers and networks you are authorized to manage.*

1. **Choose a game** on the home screen (`Counter-Strike 2`, `Deadlock`, `Marathon`, `THE FINALS`, or `CS2 Perfect World`).
2. **Wait a moment for latency & firewall checks** to finish (or click **Refresh** anytime).
3. **Click server rows to select them** — clicking a row checks its box so you can act on it, **it does not change your firewall yet**.
4. **Apply your choice** using the bottom bar:
   - Want to skip specific regions? Select those unwanted servers and click **Block Selected**.
   - Prefer only 2 or 3 good servers? Select your favorite servers, click **+ Save as Preset**, leave **"Selected servers are ALLOWED"** checked, and click **Save & Apply**.
   - Want to return to normal anytime? Click **Unblock All (This Game)** on the dashboard, or choose **Unblock and Exit** when closing the app.

---

## Frequently asked questions

### Will ServerPicker+ guarantee a specific matchmaking server?
No. Blocking relay regions removes them as routes your computer can reach, which guides matchmaking toward what's left, but the game's matchmaker still decides the final server.

### Can I use it when playing with friends from other regions?
Yes, that's one of the main reasons people use it. If friends live far apart, leaving a shared middle-ground region unblocked while blocking distant regions can help avoid matches heavily skewed toward one player. Everyone in the party still depends on their own ISP routing and the game's matchmaking rules.

### Will it lower my ping?
Sometimes avoiding faraway or badly routed regions gives you steadier, lower-ping matches, especially when matchmaking would otherwise put you out of region. However, it cannot speed up your internet connection or improve routing to servers that are already the closest ones to you.

### Why is administrator / `sudo` permission required?
Creating and removing operating-system firewall rules (Windows Firewall and Linux `iptables`) requires elevated permissions. ServerPicker+ does not alter game files and only manages its own tagged firewall rules.

### Is ServerPicker+ a VPN?
No. It does not route, encrypt, or tunnel your internet traffic through third-party servers. Your connection stays direct between your PC and Valve/game servers.

### Does ServerPicker+ modify my game files?
No. It never modifies CS2, Deadlock, Marathon, THE FINALS, or Steam files.

### Can I close the application after blocking servers?
Yes. In **Settings → General**, you can choose whether closing the window exits completely or minimizes to the tray, and whether active blocks should stay active or prompt/unblock on exit.

### What if matchmaking takes longer or fails to confirm a match?
If you block too many regions—or block every low-ping region near you—the matchmaker may take longer to find a match or fail to confirm one. Try unblocking one or two nearby backup regions, or click **Unblock All (This Game)** to reset quickly.

### What does "Unblocked" mean?
**Unblocked** means ServerPicker+ does not have an active block rule for that server on your PC. If your router, ISP, VPN, or an external company/school firewall already blocks that region, ServerPicker+ cannot override those external rules.

### What happens if I previously used Server Picker X?
ServerPicker+ checks for older `server_picker_x_*` firewall rules at startup and lets you review or clean them safely under **Settings → Recovery** without deleting them automatically behind your back. It can also migrate your old `settings.json` automatically on first run while keeping a backup. Ambiguous third-party rules are left untouched.

### Is it officially approved by Valve or other game publishers?
No. ServerPicker+ is an independent community open-source tool and has no affiliation with or endorsement from Valve, Bungie, Embark Studios, or anti-cheat providers.

### Why is Windows showing a security warning?
Because the portable `.exe` is currently unsigned (open-source community builds don't include an expensive commercial EV code-signing certificate). Always download directly from this repository's official Releases page and verify `SHA256SUMS.txt` before running.

### Is Linux supported?
Linux support is currently experimental via `ServerPickerPlus-v1.0.0-beta.1-linux-x64.tar.gz` and `./RunServerPickerPlus.sh` for 64-bit desktops using standard `iptables` (`sudo`). I primarily develop and test on Windows, so distribution-specific tray, audio, and `iptables` edge cases haven't been thoroughly tested across Linux desktop environments—feedback and PRs from Linux users are very welcome.

### How do I report a problem?
Open an issue on the [GitHub Issues page](https://github.com/fahim-dskun/serverpicker-plus/issues) and include:
- Your OS (e.g., Windows 11, Ubuntu 24.04) and ServerPicker+ version (`1.0.0-beta.1`)
- What you expected vs. what happened
- Non-sensitive log entries from **Settings → About → Open Log Directory** (`logs\server_picker_plus_log.txt`, omitting any personal info)

---

## Troubleshooting

| Issue | Likely Cause | What to Try |
| :--- | :--- | :--- |
| **"Unable to load servers"** on launch | No internet access or Steam SDR API temporarily unreachable | Check internet/DNS in **Settings → Diagnostics**, disable strict VPNs temporarily, and click **Retry Connection**. |
| **Buttons do nothing / firewall errors** | App launched without Administrator (`sudo`) rights or missing adjacent files | On Windows, run `ServerPickerPlus.exe` from the extracted folder with UAC approved. On Linux, launch via `./RunServerPickerPlus.sh`. |
| **Servers show `—` or `Unreachable`** | Active block, strict VPN/router firewall, or offline relays | Unblock the region and click **Refresh**, or run **Settings → Diagnostics**. |
| **No UI sound when clicking** | Audio disabled, volume at `0%`, or no output device / Linux audio player | Open **Settings → Audio**, ensure switch is ON and volume > 0%, check the status line below the slider, or click **Restore Defaults (30%)**. |
| **"Leftover / Legacy rules detected" banner** | Previous session crashed/exited with blocks active, or old Server Picker X rules exist | Click **Clean Up Rules (All Games)** or inspect details in **Settings → Recovery**. |

---

<details>
<summary>Platform requirements &amp; technical architecture (for power users &amp; contributors)</summary>

### Platform Requirements
- **Windows**: Windows 10 / Windows 11 (x64), Windows Defender Firewall service enabled (`INetFwPolicy2` COM API), Administrator elevation for live firewall edits. Runtime ships self-contained (`.NET 10` bundled).
- **Linux**: 64-bit Linux with `iptables` (`sudo`), X11 or Wayland desktop environment, optional `pw-play` / `paplay` / `aplay` for UI audio, optional SNI/AppIndicator extension for system tray.

### Architecture & Config Locations
- **UI & Pattern**: C# / `.NET 10`, **Avalonia UI 12**, **CommunityToolkit.Mvvm**, **Microsoft.Extensions.DependencyInjection**
- **Firewall Ownership**: Explicit `ServerPickerPlus` rule naming, grouping, and `SP+|v1|` metadata on Windows; isolated `SERVERPICKER_PLUS` `iptables` chain on Linux. System-wide resets (`netsh advfirewall reset` / `iptables -F`) are never executed.
- **Audio Pipeline**: In-memory 16-bit PCM synthesis played through Windows `winmm.dll` (`waveOut`) with event synchronization, or `pw-play`/`paplay`/`aplay` on Linux.
- **User Data Paths**: `%AppData%\ServerPickerPlus\` (Windows) or `~/.config/ServerPickerPlus/` (Linux) for `settings.json`, logs (`server_picker_plus_log.txt`), and backups.
- **Automated Test Scope**: `ServerPickerX.Tests` exercises mocked firewall, settings, ping, diagnostics, lifecycle, audio, and versioning layers. See [`docs/TESTING.md`](docs/TESTING.md) for current verification status and critical safety checks.

</details>

<details>
<summary>Building from source (Developers)</summary>

```bash
git clone https://github.com/fahim-dskun/serverpicker-plus.git
cd serverpicker-plus

# Restore & Debug Build
dotnet restore ServerPickerX.slnx
dotnet build ServerPickerX.slnx -c Debug

# Run Automated Unit Tests (mocked firewall & network layers)
dotnet test ServerPickerX.Tests.slnx

# Run Non-Elevated UI Preview Host (safe fake firewall + real interface audio)
dotnet run --project .\ServerPickerPlus.Preview\ServerPickerPlus.Preview.csproj -c Debug

# Publish Single-File Release Builds
dotnet publish ServerPickerX.slnx -c Release -r win-x64
dotnet publish ServerPickerX.slnx -c Release -r linux-x64
```

Release outputs are written to `ServerPickerX/bin/Release/net10.0/<win-x64|linux-x64>/publish/`.

</details>

---

## Credits & Attribution

**ServerPicker+** is built on [**Server Picker X**](https://github.com/FN-FAL113/server-picker-x), originally developed by [**FN-FAL113**](https://github.com/FN-FAL113). The original project provides the foundation for game server management and Steam Datagram Relay support, while ServerPicker+—maintained by [**fahim-dskun**](https://github.com/fahim-dskun/serverpicker-plus)—focuses on a redesigned OLED interface, original branding, improved presets, interactive audio/visual polish, network diagnostics, and application-scoped recovery.

See [`docs/ASSETS_AND_LICENSING.md`](docs/ASSETS_AND_LICENSING.md) and [`CHANGELOG.md`](CHANGELOG.md) for complete modification notices, asset attribution, and version history.

---

## License & Disclaimer

Licensed under the [**GNU General Public License v3.0 (GPL-3.0)**](LICENSE).

This project is not affiliated with, endorsed by, or associated with Valve Corporation, Bungie, Embark Studios, or any game publisher. All game names and trademarks belong to their respective owners. Use ServerPicker+ only on computers and networks you are authorized to administer.
