# Assets, Attribution & Licensing Notes

## License & Fork Modification Notice

**ServerPicker+** is a modified fork of **Server Picker X** originally created by **FN-FAL113** (`https://github.com/FN-FAL113/server-picker-x`), licensed under the **GNU General Public License v3.0 (GPL-3.0)** ([LICENSE](../LICENSE)).

In compliance with Section 5(a) of GPL v3, this fork carries prominent notices identifying modifications made by **fahim-dskun** (`2026-12-05`) and retains all original upstream copyright and license notices.

> **Disclaimer**: ServerPicker+ is an unofficial, independently maintained community project. It is **not affiliated with, endorsed by, sponsored by, or associated with** Valve Corporation, Bungie, Inc., Embark Studios AB, NEXON, or any game publisher or anti-cheat provider. Attribution and non-affiliation disclaimers identify ownership only and **do not** grant redistribution rights for third-party trademarks or copyrighted artwork.

---

## Custom Game Icons & Publisher Notices

The four game icons stored in `ServerPickerX/Assets/games/` (`512×512` RGBA PNG) were supplied by the maintainer (`fahim-dskun`) as **custom AI-generated (ChatGPT), game-inspired artwork** created specifically to complement ServerPicker+'s rounded card system without bundling third-party binary game icons:

| File | Game | Visual Subject / Basis | Dimensions & Size | Status & License |
|------|------|------------------------|-------------------|------------------|
| `ServerPickerX/Assets/games/cs.png` | Counter-Strike 2 | Game-inspired tactical emblem + ServerPicker+ rack motif | 512×512 PNG (~323 KB) | Custom AI-generated fork asset; distributed under GPL-3.0 without Valve affiliation. |
| `ServerPickerX/Assets/games/deadlock.png` | Deadlock | Game-inspired noire emblem + ServerPicker+ rack motif | 512×512 PNG (~316 KB) | Custom AI-generated fork asset; distributed under GPL-3.0 without Valve affiliation. |
| `ServerPickerX/Assets/games/marathon.png` | Marathon | Game-inspired sci-fi runner emblem + ServerPicker+ rack motif | 512×512 PNG (~268 KB) | Custom AI-generated fork asset; distributed under GPL-3.0 without Bungie affiliation. |
| `ServerPickerX/Assets/games/finals.png` | THE FINALS | Game-inspired arena emblem + ServerPicker+ rack motif | 512×512 PNG (~318 KB) | Custom AI-generated fork asset; distributed under GPL-3.0 without Embark affiliation. |

### Non-Affiliation & Trademark Acknowledgments

While the icons in `ServerPickerX/Assets/games/` are custom AI-generated artwork rather than copied proprietary game logos, the game titles, references, and visual inspiration remain associated with their respective publishers:

- **Counter-Strike 2**, **Deadlock**, and **Steam** are trademarks and/or registered trademarks of **Valve Corporation**.
- **Marathon** is a registered trademark of **Bungie, Inc.**
- **THE FINALS** and **Embark** are trademarks and/or registered trademarks of **Embark Studios AB**.

Repository, social, and release graphics under `docs/branding/` (`README-banner.png`, `social-preview.png`, `release-banner.png`) use exclusively original monochromatic **ServerPicker+** branding.

---

## Upstream & Original Brand Artwork

- Country flag icons under `ServerPickerX/Assets/flags/` originate from the upstream **Server Picker X** repository (`FN-FAL113/server-picker-x`).
- Original ServerPicker+ vector marks, multi-resolution Windows `.ico` icons, Linux freedesktop hicolor icons, `.desktop` template, and repository/release banners under `ServerPickerX/Assets/branding/` and `docs/branding/` were created originally for **ServerPicker+** and are licensed under **GPL-3.0** (`LICENSE`). See [BRAND_GUIDELINES.md](branding/BRAND_GUIDELINES.md).

---

## Third-Party Software Dependencies

- **Avalonia UI** (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Fonts.Inter`) — MIT License
- **CommunityToolkit.Mvvm** — MIT License
- **Microsoft.Extensions.DependencyInjection** — MIT License
- **MessageBox.Avalonia** — MIT License
- **xUnit / Moq** (test suite only) — Apache-2.0 / BSD-3-Clause
