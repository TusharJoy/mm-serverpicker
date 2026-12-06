# ServerPicker+ Brand Guidelines

## 1. Brand Identity Overview

**ServerPicker+** is a monochromatic, True OLED Black desktop utility for game server latency monitoring and region firewall management on Windows and Linux.

- **Wordmark**: `ServerPicker+`
- **Core Tagline**: `Your game. Your servers. Your choice.`
- **Short Descriptor**: `Modern game server management.`
- **Visual Principle**: Pure black and charcoal surfaces paired with crisp white/silver geometry and hairline borders. No purple tints, blue-tinted backgrounds, rainbow accents, or heavy glassmorphism.

---

## 2. Logo System & Variants

All primary brand artwork lives under `ServerPickerX/Assets/branding/` (embedded in the app binary as Avalonia resources) and `docs/branding/` (repository documentation and release banners, excluded from the runtime executable).

### Primary Mark (`logo.svg` / `logo.png`)
- Two-tier rounded-rack server outline with indicator nodes and a clean `+` selector emblem on an elevated `#101010` rounded-square container (`#292929` hairline border).
- Minimum rendered size in UI: **16 px** (compact inline mark), **48–64 px** (About page / dialogs), **128+ px** (splash / documentation).
- Clear space: Maintain at least **12.5%** of the mark's width on all sides when paired with text or UI chrome.

### Symbol Mark (`logo-symbol.svg`)
- Standalone icon-only variant without wordmark (`1024x1024` vector source). Used when space does not permit text or inside app containers.

### Horizontal Lockup (`logo-horizontal.svg`)
- Left-aligned primary mark paired with `ServerPicker+` wordmark and tagline (`1280x360`). Ideal for wide headers, documentation banners, and onboarding panels.

### Stacked Lockup (`logo-stacked.svg`)
- Centered vertical composition of the mark, wordmark, and tagline (`960x840`). Suitable for square cards and repository previews.

### Desktop & Taskbar App Icon (`app-icon.svg`, `app-icon-small.svg`, `app-icon.ico`, `app-icon.png`)
- Slightly deeper `#080808` container with crisp `#292929` perimeter and `#FFFFFF` symbol strokes tuned for Windows Desktop, File Explorer, Taskbar, and `Alt+Tab` switchers.
- `app-icon-small.svg` provides optically simplified, heavier strokes (`16 px – 32 px`) with the decorative status dash omitted so small taskbar/Explorer tiles remain legible.
- Multi-resolution Windows `app-icon.ico` embeds lossless PNG frames at `16, 20, 24, 32, 40, 48, 64, 128, 256` px.

### System Tray Icons (`tray-dark.*` / `tray-light.*`)
- **Dark Taskbar Variant** (`tray-dark.svg`, `tray-dark.ico`, `tray-dark-{16,20,24,32}.png`, `tray-dark.png`): Crisp white `#FFFFFF` open silhouette with transparent background.
- **Light Taskbar Variant** (`tray-light.svg`, `tray-light.ico`, `tray-light-{16,20,24,32}.png`, `tray-light.png`): High-contrast `#101010` charcoal silhouette with transparent background for light Windows themes.
- Theme detection at startup reads `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\SystemUsesLightTheme` (falling back safely to `tray-dark.ico`).

### Linux Desktop Integration (`ServerPickerX/Assets/branding/linux/`)
- Scalable icon: `serverpicker-plus.svg`
- Freedesktop hicolor raster set: `hicolor/{16,24,32,48,64,128,256,512}x{size}/apps/serverpicker-plus.png`
- Desktop entry template: `serverpicker-plus.desktop` (maps `Icon=serverpicker-plus`).

---

## 3. Color Palette

### Brand & Surface Tokens
| Role | Hex | Usage |
| :--- | :--- | :--- |
| Main Canvas (OLED Black) | `#000000` | Window canvas, README/release banner backdrop |
| Shell / Container Fill | `#080808` | Sidebar, title bar, desktop icon base |
| Primary Card / Logo Surface | `#101010` | Cards, server rows, primary logo tile |
| Elevated Surface | `#181818` | Dialogs, toolbars, dropdowns |
| Hover Surface | `#1C1C1C` | Interactive hover fill |
| Selected Surface | `#202020` | Selected cards/navigation states |
| Default Hairline Border | `#262626` – `#292929` | Card outlines, logo container stroke |
| Hover Border / Spotlight | `#555555` – `#FFFFFF` | Cursor spotlight & focus rings |
| Primary Text / Symbol Ink | `#FFFFFF` / `#F5F5F5` | Headings, active symbols |
| Secondary Text | `#A3A3A3` – `#C0C0C0` | Taglines, descriptors |
| Muted Text | `#787878` – `#808080` | Metadata, footnotes |

### Operational Semantic Colors
Semantic colors are reserved strictly for live server state, firewall validation, and safety warnings — never as decorative brand backgrounds:
- **Unblocked / Healthy / Reachable**: Emerald (`#22C55E` / `#4ADE80`)
- **Warning / Partial / Caution**: Amber (`#F59E0B` / `#FBBF24`)
- **Blocked / Error / Destructive**: Red (`#EF4444` / `#F87171`)

---

## 4. Typography & Iconography

- **Primary UI Font Stack**: `Inter`, `Segoe UI`, `Arial`, `sans-serif` (matching Avalonia shell typography).
- **Wordmark Styling**: Semibold/Bold geometric sans (`700`), slight negative tracking (`-0.02em`), tight pairing between `ServerPicker` and the `+` suffix.
- **Third-Party Artwork Rules**:
  - Original game icons under `ServerPickerX/Assets/games/` (`cs.png`, `deadlock.png`, `marathon.png`, `finals.png`) remain inside the application game selector only.
  - Promotional banners, social previews, and release graphics **must not** include third-party game logos or trademarks.

---

## 5. Documentation & Release Banners (`docs/branding/`)

These assets are excluded from compiled binaries and live solely in `docs/branding/`:

| File | Dimensions | Purpose |
| :--- | :--- | :--- |
| `README-banner.svg` / `.png` | `1600 x 600` | GitHub README top hero banner |
| `social-preview.svg` / `.png` | `1280 x 640` | GitHub repository social preview (< 1 MB PNG) |
| `release-banner.svg` / `.png` | `1920 x 1080` | Editable release card (`<text id="release-version">`) |
| `project-avatar.png` | `512 x 512` | Square maintainer/project avatar |

### Updating for Future Releases
To update the release graphic for a new version (e.g., `V1.1` or `v1.1.0`):
1. Edit `<text id="release-version">` inside `docs/branding/release-banner.svg`.
2. Regenerate all PNG and `.ico` outputs reproducibly with:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/generate-brand-assets.ps1
   ```
3. Visually inspect the rendered PNGs before tagging or publishing.

---

## 6. Licensing

All original ServerPicker+ vector marks, icons, banners, and scripts created in this repository are released under the **GNU General Public License v3.0 (GPL-3.0)**, matching `LICENSE`. Upstream inspiration from `FN-FAL113/server-picker-x` and any third-party game icons are documented in `docs/ASSETS_AND_LICENSING.md`.
