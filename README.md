<div align="center">

<img src="tools/icon-preview.png" width="96" alt="MiniLaunch icon" />

# MiniLaunch

### Press a hotkey. Type. Launch. That's it.

A tiny Windows launcher that stays out of your way — **no installer, no .NET needed, no background CPU usage.**

<img src="https://img.shields.io/badge/exe-3.8MB-blue" alt="3.8 MB executable" />
<img src="https://img.shields.io/badge/memory-13.9MB-brightgreen" alt="13.9 MB private memory" />
<img src="https://img.shields.io/badge/idle_CPU-0.000%25-brightgreen" alt="0% idle CPU" />
<img src="https://img.shields.io/badge/platform-Windows_10%2B-0078D4" alt="Windows 10+" />
<img src="https://img.shields.io/badge/license-MIT-green" alt="MIT License" />

</div>

---

## Why you'll like it

- **Fast to invoke.** Press `Ctrl+Space` (or any hotkey you pick), type a few letters, hit `Enter`. Done.
- **Finds everything you use.** Start Menu apps, installed programs, Microsoft Store apps, folders, and your own favorite websites.
- **Speaks your shorthand.** Search Chinese app names by full pinyin (`qidongqi`), initials (`qdq`), or any middle part (`hy` → 腾讯会议). Common aliases like `wx` → 微信 also work. Multiple words combine with AND — e.g. `docker 微信`.
- **Learns what you use.** Frequently and recently used entries float to the top automatically.
- **Add your own shortcuts.** Drag an `.exe` or shortcut into the window, add folder shortcuts, or save favorite websites to open in your default browser.
- **Barely there.** A single **3.8 MB** exe. **No installer, no .NET runtime required.** Sits quietly in the tray with **0% idle CPU** and about **14 MB** of memory — no growth over time.
- **Private by design.** Everything runs locally; your config and history stay in `%APPDATA%\MiniLaunch\`.

---

## Features

| Feature | What it does |
| --- | --- |
| Global hotkey | Default `Ctrl+Space`; change it anytime from the tray menu — applies immediately, no restart |
| Smart search | Space-separated words must all match; names, paths, pinyin and aliases are searched; best matches first |
| Pinyin & aliases | Full pinyin, initials or middle segments for Chinese names; `wx` finds 微信 |
| Multi-source results | Start Menu, registry uninstall entries, Microsoft Store apps, folders, custom items and websites in one list |
| Usage ranking | Frequently used and recent entries rise to the top |
| Drag & drop | Drop an `.exe` or shortcut onto the window to add it |
| Folder shortcuts | Pick a folder from the tray and name it; `Enter` opens it directly |
| Website shortcuts | Save name + URL; open in your default browser; edit window lists saved sites as clickable tags |
| Tray menu | Set hotkey / Add app / Add folder / Add website / Rescan / Start with Windows / Quit |
| Auto-start | Optional, with safe self-repair if the exe moves |
| Fully offline | No accounts, no network calls, no telemetry |

---

## Screenshots

| Main window | Search |
| --- | --- |
| <img src="docs/screenshots/main-empty.png" width="400" alt="Main window" /> | <img src="docs/screenshots/main-search.png" width="400" alt="Search" /> |
| **Pinyin search** | **Hotkey recorder** |
| <img src="docs/screenshots/main-pinyin.png" width="400" alt="Pinyin search" /> | <img src="docs/screenshots/hotkey-dialog.png" width="220" alt="Hotkey dialog" /> |
| **Website entry** | **Website dialog** |
| <img src="docs/screenshots/main-web.png" width="400" alt="Website entry" /> | <img src="docs/screenshots/web-dialog.png" width="280" alt="Website dialog" /> |

---

## Download

Grab the latest `MiniLaunch.exe` from the Releases page — **no install step, just double-click it.**

| Platform | Releases | Notes |
| --- | --- | --- |
| GitHub | [ser1993ching/MiniLaunch/releases](https://github.com/ser1993ching/MiniLaunch/releases) | `MiniLaunch.exe`, `MiniLaunch-<version>-win-x64.zip` |
| Gitee | [yangwei01/mini-launch/releases](https://gitee.com/yangwei01/mini-launch/releases) | Same files, usually much faster from mainland China |

> If Windows shows the blue "Windows protected your PC" prompt, click **More info → Run anyway**.
> Old versions are never removed — every release stays available on the Releases page.

---

## Getting started

1. Download and run `MiniLaunch.exe`. It starts in the system tray.
2. Press `Ctrl+Space` to open it.
3. Type part of a program or website name and press `Enter`.

**Requirements:** Windows 10 1607+ or Windows 11 (64-bit). Nothing else — no .NET runtime, no installer.

**Tips:**
- Hotkey not working? `Ctrl+Space` is often taken by the Chinese IME. Open the tray menu → *Set hotkey…* and record a different combo.
- Add an app: drag its `.exe` or shortcut onto the window, or tray menu → *Add app…*.
- Add a website: tray menu → *Add website…*. Names, pinyin and domains are all searchable.
- Add a folder: tray menu → *Add folder…*.

---

## FAQ

**How do I change the hotkey?**
Tray menu → *Set hotkey…*. The new combination works right away and is saved.

**Is anything sent online?**
No. The app makes no network calls. Settings and usage history live in `%APPDATA%\MiniLaunch\`.

**Why does a Microsoft Store app sometimes show up a bit later?**
Store apps are cached for 7 days and scanned after the window first appears, so startup stays instant.

**How do I remove it?**
Delete `MiniLaunch.exe`. If you enabled auto-start, turn it off in the tray menu first. Optionally delete `%APPDATA%\MiniLaunch\`.

---

## Version history

| Version | Highlights |
| --- | --- |
| **1.8** | Native AOT build: exe shrinks from 12.1 MB to **3.8 MB**, ~13.9 MB memory, still 0% idle CPU |
| 1.7 | New app icon with clean rounded corners |
| 1.6 | Reliability & UI fixes, folder shortcut tag list |
| 1.5 | Website quick-access shortcuts |
| 1.4 | Full pinyin search + usage-first ranking |
| 1.3 / 1.2 / 1.1 / 1.0 | Initial public builds, folder shortcuts, search improvements |

Full release notes for every version are on the Releases page.

---

## Build from source

For contributors. Requires .NET 8 SDK, and for publishing: VS Build Tools (MSVC linker) + Windows SDK.

```bash
# debug build + self-test
cd MiniLaunch && dotnet build
./artifacts/bin/MiniLaunch/debug/MiniLaunch.exe --selftest

# NativeAOT release build → artifacts/publish/MiniLaunch/release_win-x64/
dotnet publish MiniLaunch/MiniLaunch.csproj -c Release -r win-x64 --self-contained
```

Tech notes for contributors (architecture, conventions, pitfalls) are in [`AGENTS.md`](AGENTS.md).

---

## License

[MIT License](LICENSE) — Copyright (c) 2026 yangwei
